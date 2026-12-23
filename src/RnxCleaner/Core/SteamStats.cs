using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace RnxCleaner.Core;

/// <summary>
/// Logros y estadisticas de Steam, escrito desde cero en C# a partir de como funciona Steam Achievement Manager
/// (gibbed, licencia zlib). No lleva ningun exe ni libreria: usa el steamclient64.dll del propio Steam instalado.
/// Steam ata cada proceso a un unico juego, asi que el trabajo con Steam lo hace un proceso hijo de RNX
/// (el mismo exe con --steam-worker) y la ventana principal nunca carga nada de Steam.
/// </summary>
public static class SteamStats
{
    public sealed record Game(uint Id, string Name, string? Image);
    public sealed record Achievement(string Id, string Name, string Desc, bool Achieved, long Unlock, string? Icon, string? IconGray, bool Hidden, bool Protected);
    public sealed record Stat(string Id, string Name, bool IsFloat, double Value, bool IncrementOnly, bool Protected);
    public sealed record GameData(uint Id, string Name, List<Achievement> Achievements, List<Stat> Stats);
    public sealed record Changes(Dictionary<string, bool> Achievements, Dictionary<string, double> Stats);

    /// <summary>Error con un codigo corto (nosteam, notrunning, stats, schema, timeout, store, ...) que la pagina traduce.</summary>
    public sealed class SteamError(string code, string? detail = null) : Exception(detail ?? code)
    {
        public string Code { get; } = code;
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static string GamesCache => Path.Combine(AppPaths.Root, "steam_games.xml");

    public static string IconUrl(uint app, string file) => $"https://cdn.steamstatic.com/steamcommunity/public/images/apps/{app}/{file}";

    // =====================================================================================================
    // Lado de la ventana: lanza el proceso hijo y habla con el por lineas JSON
    // =====================================================================================================

    /// <summary>Juegos de la cuenta con logros. Descarga (o usa la copia guardada de) la lista de juegos con logros de SAM.</summary>
    public static async Task<List<Game>> ListGamesAsync(CancellationToken ct)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner");
            var xml = await http.GetByteArrayAsync("https://gib.me/sam/games.xml", ct);
            if (xml.Length > 1000) await File.WriteAllBytesAsync(GamesCache, xml, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Logger.Warn("Steam: lista de juegos sin conexion, uso la guardada (" + ex.Message + ")"); }

        using var w = Session.Start("list");
        var reply = await w.AskAsync(new { cmd = "list", file = GamesCache }, TimeSpan.FromMinutes(2), ct);
        return reply.GetProperty("games").Deserialize<List<Game>>(Json) ?? [];
    }

    /// <summary>Un juego abierto: mientras vive, Steam muestra que estas jugando a el.</summary>
    public sealed class Session : IDisposable
    {
        private readonly Process _p;
        private readonly SemaphoreSlim _lock = new(1, 1);
        public uint AppId { get; }

        private Session(Process p, uint app) { _p = p; AppId = app; }

        public static Session Start(string arg)
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, "--steam-worker " + arg)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardInputEncoding = new UTF8Encoding(false),
            };
            var p = Process.Start(psi) ?? throw new SteamError("start");
            return new Session(p, uint.TryParse(arg, out var a) ? a : 0);
        }

        public static Session Open(uint app) => Start(app.ToString());

        public async Task<JsonElement> AskAsync(object cmd, TimeSpan timeout, CancellationToken ct)
        {
            await _lock.WaitAsync(ct);
            try
            {
                await _p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(cmd, Json));
                await _p.StandardInput.FlushAsync(ct);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeout);
                string? line;
                try { line = await _p.StandardOutput.ReadLineAsync(cts.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new SteamError("timeout"); }
                if (line is null) throw new SteamError("crash");
                var doc = JsonDocument.Parse(line).RootElement;
                if (doc.TryGetProperty("err", out var e)) throw new SteamError(e.GetString() ?? "?", doc.TryGetProperty("detail", out var d) ? d.GetString() : null);
                return doc;
            }
            finally { _lock.Release(); }
        }

        public async Task<GameData> LoadAsync(CancellationToken ct)
            => (await AskAsync(new { cmd = "load" }, TimeSpan.FromSeconds(40), ct)).GetProperty("game").Deserialize<GameData>(Json)!;

        /// <summary>Guarda los cambios en Steam. Devuelve cuantos logros y estadisticas se han guardado.</summary>
        public async Task<(int ach, int stats)> StoreAsync(Changes ch, CancellationToken ct)
        {
            var r = await AskAsync(new { cmd = "store", ach = ch.Achievements, stats = ch.Stats }, TimeSpan.FromSeconds(30), ct);
            return (r.GetProperty("ach").GetInt32(), r.GetProperty("stats").GetInt32());
        }

        public void Dispose()
        {
            try { _p.StandardInput.Close(); } catch { }
            try { if (!_p.WaitForExit(1500)) _p.Kill(); } catch { }
            _p.Dispose();
        }
    }

    // =====================================================================================================
    // Lado del proceso hijo (--steam-worker list | <appid>)
    // =====================================================================================================

    public static void RunWorker(string arg)
    {
        var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        void Reply(object o) => stdout.WriteLine(JsonSerializer.Serialize(o, Json));

        uint app = uint.TryParse(arg, out var a) ? a : 0;
        Native? st = null;
        string? initErr = null;
        try { st = Native.Connect(app); }
        catch (SteamError ex) { initErr = ex.Code; }
        catch (Exception ex) { initErr = "notrunning"; Logger.Warn("Steam: " + ex.Message); }

        GameData? last = null;
        string? line;
        while ((line = stdin.ReadLine()) is not null)
        {
            try
            {
                if (st is null) throw new SteamError(initErr ?? "notrunning");
                var cmd = JsonDocument.Parse(line).RootElement;
                switch (cmd.GetProperty("cmd").GetString())
                {
                    case "list":
                        Reply(new { games = st.ListGames(cmd.GetProperty("file").GetString()!) });
                        break;
                    case "load":
                        last = st.Load(app);
                        Reply(new { game = last });
                        break;
                    case "store":
                        if (last is null) throw new SteamError("stats");
                        var ach = cmd.GetProperty("ach").Deserialize<Dictionary<string, bool>>() ?? [];
                        var stats = cmd.GetProperty("stats").Deserialize<Dictionary<string, double>>() ?? [];
                        var (na, ns) = st.Store(last, ach, stats);
                        Reply(new { ach = na, stats = ns });
                        break;
                    default: throw new SteamError("cmd");
                }
            }
            catch (SteamError ex) { Reply(new { err = ex.Code, detail = ex.Message }); }
            catch (Exception ex) { Reply(new { err = "crash", detail = ex.Message }); }
        }
        st?.Dispose();
    }

    /// <summary>Llamadas a las interfaces de steamclient64.dll (tablas de funciones virtuales, como en C++).</summary>
    private sealed class Native : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetDllDirectory(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)] private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] private delegate IntPtr CreateInterfaceFn(string version, IntPtr rc);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool GetCallbackFn(int pipe, out CallbackMsg msg, out int call);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool FreeCallbackFn(int pipe);

        [StructLayout(LayoutKind.Sequential)] private struct CallbackMsg { public int User; public int Id; public IntPtr Param; public int Size; }

        // Firmas (x64: "this" va en el primer argumento)
        private delegate int IntFn(IntPtr self);
        private delegate uint UIntFn(IntPtr self);
        private delegate int Int1Fn(IntPtr self, int a);
        [return: MarshalAs(UnmanagedType.I1)] private delegate bool Bool1Fn(IntPtr self, int a);
        private delegate void Void2Fn(IntPtr self, int a, int b);
        private delegate IntPtr IfaceUserFn(IntPtr self, int user, int pipe, IntPtr version);
        private delegate IntPtr IfacePipeFn(IntPtr self, int pipe, IntPtr version);
        private delegate void SteamIdFn(IntPtr self, out ulong id);
        private delegate ulong RequestStatsFn(IntPtr self, ulong steamId);
        [return: MarshalAs(UnmanagedType.I1)] private delegate bool BoolFn(IntPtr self);
        [return: MarshalAs(UnmanagedType.I1)] private delegate bool BoolUIntFn(IntPtr self, uint a);
        [return: MarshalAs(UnmanagedType.I1)] private delegate bool NameFn(IntPtr self, IntPtr name);
        [return: MarshalAs(UnmanagedType.I1)] private delegate bool AchTimeFn(IntPtr self, IntPtr name, [MarshalAs(UnmanagedType.I1)] out bool achieved, out uint time);
        [return: MarshalAs(UnmanagedType.I1)] private delegate bool GetIntFn(IntPtr self, IntPtr name, out int v);
        [return: MarshalAs(UnmanagedType.I1)] private delegate bool GetFloatFn(IntPtr self, IntPtr name, out float v);
        [return: MarshalAs(UnmanagedType.I1)] private delegate bool SetIntFn(IntPtr self, IntPtr name, int v);
        [return: MarshalAs(UnmanagedType.I1)] private delegate bool SetFloatFn(IntPtr self, IntPtr name, float v);
        private delegate IntPtr StrFn(IntPtr self);
        private delegate int AppDataFn(IntPtr self, uint app, IntPtr key, IntPtr value, int len);

        private static GetCallbackFn? _getCb;
        private static FreeCallbackFn? _freeCb;
        private IntPtr _client, _stats, _user, _apps1, _apps8;
        private int _pipe, _hUser;
        private readonly string _steamDir;

        private Native(string dir) { _steamDir = dir; }

        private static T Fn<T>(IntPtr obj, int index) where T : Delegate
        {
            var vtable = Marshal.ReadIntPtr(obj);
            return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, index * IntPtr.Size));
        }

        /// <summary>Texto UTF-8 terminado en cero en memoria nativa (Steam no admite cadenas de .NET).</summary>
        private sealed class Utf8 : IDisposable
        {
            public IntPtr Ptr { get; }
            public Utf8(string s)
            {
                var b = Encoding.UTF8.GetBytes(s + "\0");
                Ptr = Marshal.AllocHGlobal(b.Length);
                Marshal.Copy(b, 0, Ptr, b.Length);
            }
            public void Dispose() => Marshal.FreeHGlobal(Ptr);
        }

        private static string? ReadUtf8(IntPtr p) => p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p);

        public static Native Connect(uint app)
        {
            var dir = SystemInfo.SteamPath() ?? throw new SteamError("nosteam");
            dir = Path.GetFullPath(dir);
            var dll = Path.Combine(dir, "steamclient64.dll");
            if (!File.Exists(dll)) throw new SteamError("nosteam");
            if (app != 0) Environment.SetEnvironmentVariable("SteamAppId", app.ToString());
            SetDllDirectory(dir + ";" + Path.Combine(dir, "bin"));
            var mod = LoadLibraryEx(dll, IntPtr.Zero, 8 /* LOAD_WITH_ALTERED_SEARCH_PATH */);
            if (mod == IntPtr.Zero) throw new SteamError("nosteam", "LoadLibrary " + Marshal.GetLastWin32Error());
            var ci = GetProcAddress(mod, "CreateInterface");
            var gc = GetProcAddress(mod, "Steam_BGetCallback");
            var fc = GetProcAddress(mod, "Steam_FreeLastCallback");
            if (ci == IntPtr.Zero || gc == IntPtr.Zero || fc == IntPtr.Zero) throw new SteamError("nosteam", "exports");
            _getCb = Marshal.GetDelegateForFunctionPointer<GetCallbackFn>(gc);
            _freeCb = Marshal.GetDelegateForFunctionPointer<FreeCallbackFn>(fc);

            var n = new Native(dir);
            n._client = Marshal.GetDelegateForFunctionPointer<CreateInterfaceFn>(ci)("SteamClient018", IntPtr.Zero);
            if (n._client == IntPtr.Zero) throw new SteamError("nosteam", "SteamClient018");
            n._pipe = Fn<IntFn>(n._client, 0)(n._client);                       // CreateSteamPipe
            if (n._pipe == 0) throw new SteamError("notrunning");
            n._hUser = Fn<Int1Fn>(n._client, 2)(n._client, n._pipe);            // ConnectToGlobalUser
            if (n._hUser == 0) throw new SteamError("notrunning");

            IntPtr Iface(int index, string ver, bool withUser)
            {
                using var v = new Utf8(ver);
                return withUser ? Fn<IfaceUserFn>(n._client, index)(n._client, n._hUser, n._pipe, v.Ptr)
                                : Fn<IfacePipeFn>(n._client, index)(n._client, n._pipe, v.Ptr);
            }
            var utils = Iface(9, "SteamUtils005", false);                        // GetISteamUtils
            if (app != 0 && (utils == IntPtr.Zero || Fn<UIntFn>(utils, 9)(utils) != app)) throw new SteamError("mismatch");
            n._user = Iface(5, "SteamUser012", true);                            // GetISteamUser
            n._stats = Iface(13, "STEAMUSERSTATS_INTERFACE_VERSION013", true);   // GetISteamUserStats
            n._apps1 = Iface(15, "STEAMAPPS_INTERFACE_VERSION001", true);        // GetISteamApps
            n._apps8 = Iface(15, "STEAMAPPS_INTERFACE_VERSION008", true);
            if (n._user == IntPtr.Zero || n._stats == IntPtr.Zero || n._apps1 == IntPtr.Zero || n._apps8 == IntPtr.Zero) throw new SteamError("nosteam", "interfaces");
            if (!Fn<BoolFn>(n._user, 1)(n._user)) throw new SteamError("offline");   // BLoggedOn
            return n;
        }

        public void Dispose()
        {
            try
            {
                if (_client != IntPtr.Zero && _pipe != 0)
                {
                    if (_hUser != 0) Fn<Void2Fn>(_client, 4)(_client, _pipe, _hUser);   // ReleaseUser
                    Fn<Bool1Fn>(_client, 1)(_client, _pipe);                            // ReleaseSteamPipe
                }
            }
            catch { }
            _pipe = _hUser = 0;
        }

        private string? AppData(uint app, string key)
        {
            using var k = new Utf8(key);
            var buf = Marshal.AllocHGlobal(1024);
            try
            {
                int r = Fn<AppDataFn>(_apps1, 0)(_apps1, app, k.Ptr, buf, 1024);
                return r == 0 ? null : ReadUtf8(buf);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private bool Owns(uint app) => Fn<BoolUIntFn>(_apps8, 6)(_apps8, app);
        private string Language() => ReadUtf8(Fn<StrFn>(_apps8, 4)(_apps8)) is { Length: > 0 } l ? l : "english";

        public List<Game> ListGames(string xmlFile)
        {
            var ids = new HashSet<uint>();
            try
            {
                if (File.Exists(xmlFile))
                {
                    var doc = new XmlDocument();
                    doc.Load(xmlFile);
                    foreach (XmlNode g in doc.SelectNodes("/games/game")!)
                    {
                        var type = g.Attributes?["type"]?.Value;
                        if ((type is null or "" or "normal" or "mod") && uint.TryParse(g.InnerText, out var id)) ids.Add(id);
                    }
                }
            }
            catch (Exception ex) { Logger.Warn("Steam: lista de juegos ilegible: " + ex.Message); }
            // Juegos con esquema de logros ya descargado por Steam (por si no hay lista)
            try
            {
                foreach (var f in Directory.EnumerateFiles(Path.Combine(_steamDir, "appcache", "stats"), "UserGameStatsSchema_*.bin"))
                    if (uint.TryParse(Path.GetFileNameWithoutExtension(f)["UserGameStatsSchema_".Length..], out var id)) ids.Add(id);
            }
            catch { }

            var lang = Language();
            var list = new List<Game>();
            foreach (var id in ids)
            {
                if (!Owns(id)) continue;
                var name = AppData(id, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;
                string? img = null;
                var cap = AppData(id, $"small_capsule/{lang}") ?? (lang != "english" ? AppData(id, "small_capsule/english") : null);
                if (!string.IsNullOrEmpty(cap)) img = $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{id}/{cap}";
                else if (AppData(id, "logo") is { Length: > 0 } logo) img = $"https://cdn.steamstatic.com/steamcommunity/public/images/apps/{id}/{logo}.jpg";
                list.Add(new Game(id, name.Trim(), img));
            }
            list.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        /// <summary>Pide a Steam los logros y estadisticas actuales y espera la respuesta (UserStatsReceived, 1101).</summary>
        private void RequestStats(uint app)
        {
            Fn<SteamIdFn>(_user, 2)(_user, out var steamId);                    // GetSteamID
            var call = Fn<RequestStatsFn>(_stats, 15)(_stats, steamId);         // RequestUserStats
            if (call == 0) throw new SteamError("stats");
            var until = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < until)
            {
                while (_getCb!(_pipe, out var msg, out _))
                {
                    try
                    {
                        if (msg.Id == 1101 && msg.Param != IntPtr.Zero && (uint)Marshal.ReadInt64(msg.Param) == app)
                        {
                            int result = Marshal.ReadInt32(msg.Param, 8);
                            if (result != 1) throw new SteamError(result == 2 ? "notowned" : "stats", "EResult " + result);
                            return;
                        }
                    }
                    finally { _freeCb!(_pipe); }
                }
                Thread.Sleep(50);
            }
            throw new SteamError("timeout");
        }

        public GameData Load(uint app)
        {
            RequestStats(app);
            var path = Path.Combine(_steamDir, "appcache", "stats", $"UserGameStatsSchema_{app}.bin");
            var kv = File.Exists(path) ? Kv.Load(path) : null;
            if (kv is null) throw new SteamError("schema");
            var lang = Language();
            var stats = kv[app.ToString()]["stats"];
            if (stats.Children is null) throw new SteamError("schema");

            var achs = new List<Achievement>();
            var vals = new List<Stat>();
            foreach (var s in stats.Children)
            {
                int type = s["type"].Value is string ts ? ts.ToLowerInvariant() switch { "int" => 1, "float" => 2, "avgrate" => 3, "bits" or "achievements" => 4, "groupachievements" => 5, _ => int.TryParse(ts, out var ti) ? ti : 0 }
                                                       : s["type_int"].IsSet ? s["type_int"].AsInt(0) : s["type"].AsInt(0);
                switch (type)
                {
                    case 1:
                    case 2:
                    case 3:
                    {
                        var id = s["name"].AsString("");
                        if (id.Length == 0) continue;
                        bool isFloat = type != 1;
                        bool okv; double value;
                        using (var nm = new Utf8(id))
                        {
                            if (isFloat) { okv = Fn<GetFloatFn>(_stats, 0)(_stats, nm.Ptr, out var f); value = f; }  // GetStat(float)
                            else { okv = Fn<GetIntFn>(_stats, 1)(_stats, nm.Ptr, out var i); value = i; }             // GetStat(int)
                        }
                        if (!okv) continue;
                        vals.Add(new Stat(id, Localized(s["display"]["name"], lang, id), isFloat, value,
                                          s["incrementonly"].AsBool(false), (s["permission"].AsInt(0) & 3) != 0));
                        break;
                    }
                    case 4:
                    case 5:
                        foreach (var bits in s.Children ?? [])
                        {
                            if (!bits.Name.Equals("bits", StringComparison.OrdinalIgnoreCase) || bits.Children is null) continue;
                            foreach (var bit in bits.Children)
                            {
                                var id = bit["name"].AsString("");
                                if (id.Length == 0) continue;
                                bool got; uint time;
                                using (var nm = new Utf8(id))
                                    if (!Fn<AchTimeFn>(_stats, 8)(_stats, nm.Ptr, out got, out time)) continue;   // GetAchievementAndUnlockTime
                                var d = bit["display"];
                                string icon = d["icon"].AsString(""), gray = d["icon_gray"].AsString("");
                                var name = Localized(d["name"], lang, id);
                                achs.Add(new Achievement(id, name.StartsWith('#') ? id : name, Localized(d["desc"], lang, ""), got, got ? time : 0,
                                                         icon.Length > 0 ? icon : null, gray.Length > 0 ? gray : icon.Length > 0 ? icon : null,
                                                         d["hidden"].AsBool(false), (bit["permission"].AsInt(0) & 3) != 0));
                            }
                        }
                        break;
                }
            }
            return new GameData(app, AppData(app, "name") ?? app.ToString(), achs, vals);
        }

        private static string Localized(Kv node, string lang, string fallback)
        {
            var v = node[lang].AsString("");
            if (v.Length == 0 && lang != "english") v = node["english"].AsString("");
            if (v.Length == 0) v = node.AsString("");
            return v.Length == 0 ? fallback : v;
        }

        public (int ach, int stats) Store(GameData game, Dictionary<string, bool> ach, Dictionary<string, double> stats)
        {
            int na = 0, ns = 0;
            foreach (var (id, on) in ach)
            {
                var a = game.Achievements.FirstOrDefault(x => x.Id == id);
                if (a is null || a.Protected) continue;
                using var nm = new Utf8(id);
                bool ok = on ? Fn<NameFn>(_stats, 6)(_stats, nm.Ptr) : Fn<NameFn>(_stats, 7)(_stats, nm.Ptr);   // SetAchievement / ClearAchievement
                if (!ok) throw new SteamError("store", id);
                na++;
            }
            foreach (var (id, value) in stats)
            {
                var s = game.Stats.FirstOrDefault(x => x.Id == id);
                if (s is null || s.Protected) continue;
                using var nm = new Utf8(id);
                bool ok = s.IsFloat ? Fn<SetFloatFn>(_stats, 2)(_stats, nm.Ptr, (float)value)                     // SetStat(float)
                                    : Fn<SetIntFn>(_stats, 3)(_stats, nm.Ptr, (int)Math.Round(value));            // SetStat(int)
                if (!ok) throw new SteamError("store", id);
                ns++;
            }
            if ((na > 0 || ns > 0) && !Fn<BoolFn>(_stats, 9)(_stats)) throw new SteamError("store", "StoreStats"); // StoreStats
            return (na, ns);
        }
    }

    /// <summary>Progreso de un juego: logros totales, conseguidos y los que faltan y se pueden desbloquear (no protegidos).</summary>
    public sealed record Progress(int Total, int Got, int Unlockable)
    {
        public bool Missing => Got < Total;
    }

    /// <summary>
    /// Progreso de cada juego sin abrirlo, con lo que Steam guarda en appcache\stats: el esquema dice que bit de que
    /// estadistica es cada logro y el archivo del usuario trae esos bits. Si no hay archivo del usuario, no tiene ninguno.
    /// </summary>
    public static Dictionary<uint, Progress> ReadProgress(IEnumerable<uint> apps)
    {
        var res = new Dictionary<uint, Progress>();
        try
        {
            if (SystemInfo.SteamPath() is not { } steam) return res;
            var dir = Path.Combine(steam, "appcache", "stats");
            if (!Directory.Exists(dir)) return res;
            var acct = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0) is int au && au != 0 ? au.ToString() : null;
            acct ??= Directory.EnumerateFiles(dir, "UserGameStats_*_*.bin").Select(f => Path.GetFileName(f).Split('_')).Where(p => p.Length == 3)
                              .GroupBy(p => p[1]).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
            foreach (var app in apps)
            {
                var schema = Kv.Load(Path.Combine(dir, $"UserGameStatsSchema_{app}.bin"));
                if (schema?.Children is not { Count: > 0 } top) continue;
                var cache = acct is null ? null : Kv.Load(Path.Combine(dir, $"UserGameStats_{acct}_{app}.bin"))?["cache"];
                int total = 0, got = 0, unlockable = 0;
                foreach (var s in top[0]["stats"].Children ?? [])
                {
                    var t = s["type"].Value is string ts ? ts.ToLowerInvariant() : s["type"].AsInt(0).ToString();
                    if (t is not ("4" or "5" or "bits" or "achievements" or "groupachievements")) continue;
                    uint data = cache is null ? 0 : (uint)cache[s.Name]["data"].AsInt(0);
                    foreach (var bits in s.Children ?? [])
                    {
                        if (!bits.Name.Equals("bits", StringComparison.OrdinalIgnoreCase) || bits.Children is null) continue;
                        foreach (var bit in bits.Children)
                        {
                            if (!int.TryParse(bit.Name, out var i) || i is < 0 or > 31) continue;
                            total++;
                            if ((data >> i & 1) != 0) got++;
                            else if ((bit["permission"].AsInt(0) & 3) == 0) unlockable++;
                        }
                    }
                }
                if (total > 0) res[app] = new Progress(total, got, unlockable);
            }
        }
        catch (Exception ex) { Logger.Detail("Steam progreso: " + ex.Message); }
        return res;
    }

    /// <summary>KeyValues binario de Valve (el formato de appcache\stats\UserGameStatsSchema_*.bin).</summary>
    internal sealed class Kv
    {
        private static readonly Kv None = new();
        public string Name = "";
        public object? Value;
        public bool IsSet;
        public List<Kv>? Children;

        public Kv this[string key] => Children?.FirstOrDefault(c => c.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? None;

        public string AsString(string def) => IsSet && Value is not null ? Convert.ToString(Value, System.Globalization.CultureInfo.InvariantCulture) ?? def : def;
        public int AsInt(int def) => !IsSet ? def : Value switch
        {
            int i => i, float f => (int)f, ulong u => (int)(u & 0xFFFFFFFF), uint u => (int)u,
            string s => int.TryParse(s, out var v) ? v : def, _ => def,
        };
        public bool AsBool(bool def) => !IsSet ? def : AsInt(def ? 1 : 0) != 0;

        public static Kv? Load(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var br = new BinaryReader(fs);
                var root = new Kv();
                return root.Read(br) ? root : null;
            }
            catch { return null; }
        }

        private static string ReadStr(BinaryReader br)
        {
            var bytes = new List<byte>();
            byte b;
            while ((b = br.ReadByte()) != 0) bytes.Add(b);
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        private bool Read(BinaryReader br)
        {
            Children = [];
            while (true)
            {
                byte type = br.ReadByte();
                if (type is 8 or 11) break;   // fin
                var cur = new Kv { Name = ReadStr(br) };
                switch (type)
                {
                    case 0: cur.Read(br); break;
                    case 1: cur.Value = ReadStr(br); cur.IsSet = true; break;
                    case 2: cur.Value = br.ReadInt32(); cur.IsSet = true; break;
                    case 3: cur.Value = br.ReadSingle(); cur.IsSet = true; break;
                    case 4: case 6: cur.Value = br.ReadUInt32(); cur.IsSet = true; break;
                    case 7: cur.Value = br.ReadUInt64(); cur.IsSet = true; break;
                    case 10: cur.Value = br.ReadInt64(); cur.IsSet = true; break;
                    default: throw new FormatException("KeyValues tipo " + type);
                }
                Children.Add(cur);
            }
            IsSet = true;
            return true;
        }
    }
}
