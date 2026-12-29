using System.Diagnostics;
using Microsoft.Win32;
using System.IO;
using System.Text;

namespace RnxCleaner.Core;

/// <summary>
/// Autoprueba del bloqueo de servidores (RNX_Cache_Cleaner.exe --selftest-servers informe.txt).
/// Bloquea Madrid y Paris, comprueba las reglas por la API del firewall y por netsh,
/// y deja el firewall como estaba (solo quita lo que la prueba ha puesto).
/// </summary>
public static class SelfTest
{
    public static async Task ServersAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        bool ok = true;
        void Check(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }

        try
        {
            Loc.Set("es");
            var (pops, cache) = await ServerBlocker.LoadAsync(CancellationToken.None);
            L($"Ubicaciones cargadas: {pops.Count} (desde {(cache ? "copia local" : "API de Steam")}), IPs totales: {pops.Sum(p => p.Ips.Count)}");
            Check(pops.Count > 20, "La API de Valve devuelve ubicaciones");

            var targets = new[] { "mad", "par" }.Select(c => pops.First(p => p.Code == c)).ToList();
            foreach (var t in targets) L($"  {t.Code} {t.Name} [{t.Region}]: {string.Join(", ", t.Ips)}");

            var before = ServerBlocker.BlockedRules();
            L($"Estado inicial: {before.Count} bloqueadas ({string.Join(", ", before.Keys)})");
            var preexisting = targets.Where(t => before.ContainsKey(t.Code)).Select(t => t.Code).ToHashSet();

            foreach (var t in targets) ServerBlocker.Block(t);
            var after = ServerBlocker.BlockedRules();
            foreach (var t in targets)
            {
                Check(after.ContainsKey(t.Code), $"Estado {t.Code}: aparece BLOQUEADO tras bloquear");
                var ruleIps = after.GetValueOrDefault(t.Code, "").Split(',').Select(x => x.Split('/')[0].Trim()).ToHashSet();
                Check(ruleIps.SetEquals(t.Ips), $"Regla {t.Code}: contiene exactamente sus {t.Ips.Count} IPs");
                var netsh = Netsh($"advfirewall firewall show rule name={ServerBlocker.RulePrefix}{t.Code} verbose");
                Check(netsh.Contains(t.Ips[0]) && (netsh.Contains("Block") || netsh.Contains("Bloquear")) && (netsh.Contains("Out") || netsh.Contains("Salida")),
                      $"netsh ve la regla {t.Code} (salida, bloquear, con sus IPs)");
            }

            // Sincronizacion: si la regla tiene IPs viejas, se rehace
            var fake = targets[0] with { Ips = targets[0].Ips.Take(1).ToList() };
            ServerBlocker.Block(fake);
            int synced = ServerBlocker.SyncChangedIps(pops);
            var resync = ServerBlocker.BlockedRules();
            Check(synced >= 1 && resync[fake.Code].Split(',').Length == targets[0].Ips.Count, "Si Valve cambia las IPs, la regla se actualiza sola");

            foreach (var t in targets.Where(t => !preexisting.Contains(t.Code))) ServerBlocker.Unblock(t.Code, t.Name);
            var end = ServerBlocker.BlockedRules();
            foreach (var t in targets.Where(t => !preexisting.Contains(t.Code)))
            {
                Check(!end.ContainsKey(t.Code), $"Estado {t.Code}: aparece PERMITIDO tras desbloquear");
                Check(!Netsh($"advfirewall firewall show rule name={ServerBlocker.RulePrefix}{t.Code}").Contains(t.Ips[0]), $"netsh ya no ve la regla {t.Code}");
            }
            L($"Estado final: {end.Count} bloqueadas ({string.Join(", ", end.Keys)})");
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); ok = false; }

        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>
    /// Importa el .pow incluido en un GUID de prueba (comprueba nombre y que no se duplica),
    /// lo borra, y luego aplica el plan real (que en este PC ya existe: solo se activa).
    /// Deja activo el mismo plan que habia al empezar.
    /// </summary>
    public static async Task PowerAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        bool ok = true;
        void Check(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }
        string Active(string o) => System.Text.RegularExpressions.Regex.Match(o, "[0-9a-f]{8}-[0-9a-f-]{27}").Value;
        try
        {
            Loc.Set("es");
            var s = Settings.Load();
            var startActive = Active(await PowerPlan.PowerCfg("/getactivescheme"));
            L("Plan activo al empezar: " + startActive);

            // Diagnostico: import directo con y sin GUID
            var pow = AppPaths.ExtractTool("RNX_Performance.pow")!;
            var o1 = await PowerPlan.PowerCfg($"/import \"{pow}\"");
            var g1 = System.Text.RegularExpressions.Regex.Match(o1, "[0-9a-f]{8}-[0-9a-f-]{27}").Value;
            L("Import SIN guid -> " + o1.Trim());
            if (g1.Length > 0) await PowerPlan.PowerCfg($"/delete {g1}");
            var o2 = await PowerPlan.PowerCfg($"/import \"{pow}\" 1c2d3e4f-5a6b-4c7d-8e9f-0a1b2c3d4e5f");
            L("Import CON guid -> " + o2.Trim());
            await PowerPlan.PowerCfg("/delete 1c2d3e4f-5a6b-4c7d-8e9f-0a1b2c3d4e5f");

            const string test = "0b5e1c3a-7d2f-4c8e-9a61-5f3b2d4e6a70";
            await PowerPlan.PowerCfg($"/delete {test}");
            Check(await PowerPlan.ApplyAsync(s, default, test, activate: false), "Importa el .pow incluido en un GUID de prueba");
            var list = await PowerPlan.PowerCfg("/list");
            Check(list.Contains(test) && list.Contains(PowerPlan.Name), "El plan importado aparece en powercfg con el nombre RNX Performance");
            await PowerPlan.ApplyAsync(s, default, test, activate: false);
            int copies = System.Text.RegularExpressions.Regex.Matches(await PowerPlan.PowerCfg("/list"), test).Count;
            Check(copies == 1, "Importar otra vez NO lo duplica (mismo GUID)");
            await PowerPlan.PowerCfg($"/delete {test}");
            Check(!(await PowerPlan.PowerCfg("/list")).Contains(test), "Plan de prueba borrado");

            Check(await PowerPlan.ApplyAsync(s), "Plan real RNX Performance aplicado y activo (lo que hace /todo)");
            int real = System.Text.RegularExpressions.Regex.Matches(await PowerPlan.PowerCfg("/list"), PowerPlan.Guid).Count;
            Check(real == 1, "Solo hay un RNX Performance en el sistema");

            if (startActive.Length > 0) await PowerPlan.PowerCfg($"/setactive {startActive}");
            L("Plan activo al terminar: " + Active(await PowerPlan.PowerCfg("/getactivescheme")));
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); ok = false; }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-safety: punto de restauracion, deshacer, estado, tarea programada y novedades.</summary>
    public static async Task SafetyAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        bool ok = true;
        void Check(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }
        Logger.Written += e => L("       log: " + e.Text);
        // Los datos de deshacer reales del usuario se apartan y se devuelven al final
        var undoDir = Path.Combine(AppPaths.Root, "undo");
        var undoBak = undoDir + ".selftest";
        if (Directory.Exists(undoDir)) { if (Directory.Exists(undoBak)) Directory.Delete(undoBak, true); Directory.Move(undoDir, undoBak); }
        try
        {
            Loc.Set("es");
            var s = Settings.Load();

            // 1) Punto de restauracion
            L("--- Punto de restauracion");
            var rp = await RestorePoint.CreateAsync("Todo", CancellationToken.None);
            Check(rp == StepStatus.Ok, "Punto de restauracion creado o ya habia uno de las ultimas 24 h");

            // 2) Deshacer: raton + plan de energia
            L("--- Deshacer");
            var start = await PowerPlan.ActiveAsync();
            L("Plan activo al empezar: " + start);
            Check(!Undo.Available, "Sin datos de deshacer antes de empezar");
            await PowerPlan.PowerCfg($"/setactive {PowerPlan.Balanced}");
            await Cs2Modules.ImportMouseAsync(s);
            Check(Undo.HasMouse, "Al aplicar el raton se guarda el raton anterior");
            Check(await PowerPlan.ApplyAsync(s), "Plan RNX aplicado");
            Check(Undo.SavedPower()?.Guid == PowerPlan.Balanced, "Al aplicar el plan se guarda el anterior (Equilibrado): " + Undo.SavedPower());
            var st = await Cs2Status.ReadAsync(s);
            L($"Estado: plan={st.PowerName} rnx={st.PowerIsRnx} raton={st.MouseMatches} shader={st.ShaderPath} {st.ShaderBytes} bytes");
            Check(st.PowerIsRnx, "Estado: plan RNX activo");
            Check(st.MouseMatches == true, "Estado: raton coincide con el .reg aplicado");
            Check(await Undo.RestoreAsync(), "Deshacer sin errores");
            Check((await PowerPlan.ActiveAsync())?.Guid == PowerPlan.Balanced, "Tras deshacer vuelve Equilibrado");
            Check(!Undo.Available, "Tras deshacer no queda nada pendiente");
            if (start is { } st0) await PowerPlan.PowerCfg($"/setactive {st0.Guid}");
            L("Plan activo al terminar: " + await PowerPlan.ActiveAsync());

            // 3) Tarea programada
            L("--- Tarea programada");
            bool had = Scheduler.Query().Exists;
            Check(!had, "No habia tarea antes");
            Scheduler.Apply("weekly", "full");
            var q = Scheduler.Query();
            Check(q.Exists && q.Enabled, "Tarea semanal creada y activa");
            Check(q.Next is { } n && n.DayOfWeek == DayOfWeek.Sunday && n.Hour == 12, "Proxima ejecucion domingo 12:00: " + q.Next);
            Scheduler.Apply("logon", "todo");
            Check(Scheduler.Query().Exists, "Cambiar a 'al iniciar sesion' sustituye la tarea");
            Scheduler.Apply("off", "todo");
            Check(!Scheduler.Query().Exists, "Desactivar borra la tarea");

            // 3b) Deshacer perfil NVIDIA
            L("--- Deshacer NVIDIA");
            var drs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NVIDIA Corporation", "Drs", "nvdrsdb0.bin");
            string H() { using var f = new FileStream(drs, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(f))[..16]; }
            var h0 = H();
            Check(await Cs2Modules.ImportNvidiaProfileAsync(s), "Perfil RNX importado");
            Check(Undo.HasNvidia, "Se guardaron los perfiles NVIDIA anteriores");
            L($"hash antes={h0} tras importar={H()}");
            Check(await Undo.RestoreAsync(), "Deshacer NVIDIA sin errores");
            Check(H() == h0 && !Undo.HasNvidia, "Los perfiles NVIDIA vuelven a ser identicos a los de antes");

            // 3c) Presets de servidores (deja el firewall como estaba)
            L("--- Presets de servidores");
            var (pops, _) = await ServerBlocker.LoadAsync(CancellationToken.None);
            var before = ServerBlocker.BlockedRules().Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var eu = pops.Where(p => p.Region == "eu").Select(p => p.Code).ToList();
            ServerBlocker.KeepOnly(pops, eu);
            var mid = ServerBlocker.BlockedRules();
            Check(eu.All(c => !mid.ContainsKey(c)) && pops.Where(p => p.Region != "eu").All(p => mid.ContainsKey(p.Code)), $"Solo Europa: {eu.Count} abiertas, {mid.Count} bloqueadas");
            ServerBlocker.KeepOnly(pops, pops.Select(p => p.Code).Where(c => !before.Contains(c)));
            var end = ServerBlocker.BlockedRules().Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            Check(end.SetEquals(before), $"Firewall restaurado como estaba ({end.Count} bloqueadas)");

            // 4) Novedades
            L("--- Novedades");
            var notes = Updater.NoteLines("## x\n<!--notes-->\r\n- **Uno** con `code`\r\n- Dos\r\n<!--/notes-->\nresto");
            L(string.Join("\n", notes));
            Check(notes.SequenceEqual(["**Uno** con `code`", "Dos"]), "Se extraen y limpian las novedades");
            Check(Updater.NoteLines("sin marcas").Count == 0, "Sin marcas no se muestra nada");

            // 5) Aviso de Windows
            await Notifier.ShowAsync("RNX Cache Cleaner", "Prueba del aviso de limpieza programada", 4000);
            L("[INFO] Aviso mostrado (comprobar a ojo)");
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); ok = false; }
        finally
        {
            try { if (Directory.Exists(undoDir)) Directory.Delete(undoDir, true); } catch { }
            if (Directory.Exists(undoBak)) Directory.Move(undoBak, undoDir);
        }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-network: DNS, autotuning, OEM y su deshacer. Deja todo como estaba.</summary>
    public static async Task NetworkAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        bool ok = true;
        void Check(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }
        Logger.Written += e => L("       log: " + e.Text);
        var undoDir = Path.Combine(AppPaths.Root, "undo");
        var undoBak = undoDir + ".selftest";
        if (Directory.Exists(undoDir)) { if (Directory.Exists(undoBak)) Directory.Delete(undoBak, true); Directory.Move(undoDir, undoBak); }
        string Oem0()
        {
            using var k = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64).OpenSubKey(Oem.Key);
            return string.Join(" | ", Oem.Values.Select(v => $"{v}={k?.GetValue(v)}"));
        }
        try
        {
            Loc.Set("es");
            var adapters = await NetTweaks.AdaptersAsync();
            foreach (var a in adapters) L($"Adaptador: {a.Name} (#{a.Index}) DNS fijo='{a.Static}' actual={await NetTweaks.CurrentDnsAsync(a.Index)}");
            Check(adapters.Count > 0, "Hay adaptadores fisicos conectados");
            var dnsBefore = new Dictionary<int, string>();
            foreach (var a in adapters) dnsBefore[a.Index] = await NetTweaks.CurrentDnsAsync(a.Index);
            var tcpBefore = await NetTweaks.AutoTuningAsync();
            var oemBefore = Oem0();
            L($"Autotuning antes: {tcpBefore}");
            L($"OEM antes: {oemBefore}");

            Check(await NetTweaks.ApplyAsync(CancellationToken.None) == StepStatus.Ok, "Red aplicada");
            foreach (var a in adapters) Check((await NetTweaks.CurrentDnsAsync(a.Index)) == "1.1.1.1,8.8.8.8", $"DNS de {a.Name} = 1.1.1.1, 8.8.8.8");
            Check(await NetTweaks.AutoTuningAsync() == "normal", "Autotuning en normal");
            Check(Undo.HasDns, "DNS anterior guardado para deshacer");

            Check(await Oem.ApplyAsync(CancellationToken.None) == StepStatus.Ok, "OEM aplicado");
            var oemNow = Oem0();
            L("OEM ahora: " + oemNow);
            Check(System.Text.RegularExpressions.Regex.IsMatch(oemNow, @"Model=RNX \d{5} "), "Modelo RNX + 5 cifras: " + Oem.Model());
            Check(Oem.Model() == Oem.Model(), "El modelo es siempre el mismo en este PC");
            Check(File.Exists(Oem.LogoPath) && new FileInfo(Oem.LogoPath).Length > 1000, "Logo en " + Oem.LogoPath);
            Check(Undo.HasOem, "OEM anterior guardado para deshacer");

            Check(await Undo.RestoreAsync(), "Deshacer sin errores");
            foreach (var a in adapters) Check((await NetTweaks.CurrentDnsAsync(a.Index)) == dnsBefore[a.Index], $"DNS de {a.Name} vuelve a '{dnsBefore[a.Index]}'");
            Check(await NetTweaks.AutoTuningAsync() == tcpBefore, "Autotuning vuelve a " + tcpBefore);
            Check(Oem0() == oemBefore, "Informacion OEM vuelve a la de antes");
            Check(!Undo.Available, "No queda nada pendiente de deshacer");

            var fix = AppPaths.ExtractTool("fixStoreIssues.cmd");
            Check(fix is not null && File.ReadAllBytes(fix).AsSpan().SequenceEqual(File.ReadAllBytes(@"D:\Programas Varios\fixStoreIssues.cmd")), "fixStoreIssues.cmd incluido identico al original");
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); ok = false; }
        finally
        {
            try { if (Directory.Exists(undoDir)) Directory.Delete(undoDir, true); } catch { }
            if (Directory.Exists(undoBak)) Directory.Move(undoBak, undoDir);
        }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-dnsbat: solo mide y lee (no cambia los DNS ni nada del PC).</summary>
    public static async Task DnsBatteryAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        bool ok = true;
        void Check(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }
        try
        {
            Loc.Set("es");
            Check(DnsBench.ParseServers("1.1.1.1, 8.8.8.8")?.Count == 2 && DnsBench.ParseServers("")?.Count == 0, "DNS: lee direcciones validas (y vacio = automaticos)");
            Check(DnsBench.ParseServers("1.1.1.1'); Remove-Item C:\\x; ('") is null && DnsBench.ParseServers("::1") is null && DnsBench.ParseServers("999.1.1.1") is null,
                  "DNS: rechaza lo que no es una IP (no puede acabar dentro del comando)");
            var cur = DnsBench.CurrentServers();
            L($"DNS que usa ahora el PC: {string.Join(", ", cur)} ({DnsBench.Match(cur)?.Name ?? "operador/router"})");
            var before = string.Join(",", cur);
            var res = await DnsBench.RunAsync("Tu operador");
            foreach (var r in res) L($"  {r.Provider.Name,-12} {r.Provider.Primary,-16} {(r.MedianMs is { } m ? m.ToString("0.0") + " ms" : "sin respuesta")}  ({r.Ok}/{r.Total}){(r.Current ? "  <- el actual" : "")}");
            Check(res.Count >= 3 && res.Count(r => r.MedianMs is not null) >= 2, "DNS: mide los servidores conocidos");
            Check(res.Where(r => r.MedianMs is not null).Select(r => r.MedianMs!.Value).SequenceEqual(res.Where(r => r.MedianMs is not null).Select(r => r.MedianMs!.Value).Order()), "DNS: ordenados de mas rapido a mas lento");
            Check(res.Count(r => r.Current) <= 1, "DNS: marca como mucho uno como el actual");
            Check(await DnsBench.PingAsync("192.0.2.1", "google.com", 500) is null, "DNS: un servidor que no contesta da 'sin respuesta' (sin colgarse)");
            Check(string.Join(",", DnsBench.CurrentServers()) == before, "DNS: medir no cambia los DNS del PC");

            bool has = Battery.Present();
            L($"Bateria en este PC: {(has ? "si" : "no (sobremesa: la pagina se oculta)")}");
            if (has) foreach (var b in await Battery.ReadAsync()) L($"  {b.Name} {b.Maker} {b.DesignMWh}->{b.FullMWh} mWh salud {b.HealthPct}% ciclos {b.Cycles}");
            else Check((await Battery.ReadAsync()).Count == 0, "Bateria: sin bateria no muestra nada");
            const string xml = """
                <?xml version="1.0" encoding="utf-8"?>
                <BatteryReport xmlns="http://schemas.microsoft.com/battery/2012">
                  <Batteries>
                    <Battery>
                      <Id>DELL 7FHHV0A</Id><Manufacturer>SMP</Manufacturer><SerialNumber>1234</SerialNumber>
                      <Chemistry>LION</Chemistry><LongTerm>1</LongTerm><RelativeCapacity>0</RelativeCapacity>
                      <DesignCapacity>56000</DesignCapacity><FullChargeCapacity>47040</FullChargeCapacity><CycleCount>312</CycleCount>
                    </Battery>
                  </Batteries>
                </BatteryReport>
                """;
            var p = Battery.ParseReport(xml);
            Check(p.Count == 1 && p[0].DesignMWh == 56000 && p[0].FullMWh == 47040 && p[0].Cycles == 312 && p[0].Chemistry == "Li-ion" && p[0].Maker == "SMP",
                  "Bateria: lee el informe de powercfg");
            Check(p[0].HealthPct == 84 && p[0].WearPct == 16, "Bateria: salud 84% (desgaste 16%)");
            const string sums = "34fae9f5263e3bb0fbafc27ee090247e2127eb575a8344a71cd4ca9c4d924219 *RNX_Cache_Cleaner.exe\nf9c28c4637ce92e002903b24c98f1b7cb2328ac64f3313eb287e8f29e43a514c *RNX_Cache_Cleaner_5.8.9.msi\n";
            Check(Updater.ParseSums(sums, "RNX_Cache_Cleaner.exe") == "34fae9f5263e3bb0fbafc27ee090247e2127eb575a8344a71cd4ca9c4d924219"
                  && Updater.ParseSums(sums, "RNX_Cache_Cleaner_5.8.9.msi")!.StartsWith("f9c28c") && Updater.ParseSums(sums, "otro.exe") is null,
                  "Actualizar: lee el hash de SHA256SUMS.txt (y sin el no se instala)");
            Check(Battery.ParseReport("no es xml").Count == 0 && (p[0] with { FullMWh = 60000 }).HealthPct == 100, "Bateria: informe roto = nada, y la salud nunca pasa de 100%");
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); ok = false; }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-video: todo sobre COPIAS de cs2_video.txt; los originales no se tocan.</summary>
    public static async Task VideoAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        bool ok = true;
        void Check(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }
        string Hash(string f) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))[..16] + (File.GetAttributes(f).HasFlag(FileAttributes.ReadOnly) ? " RO" : " RW");
        try
        {
            Loc.Set("es");
            var accs = Cs2Video.Accounts();
            foreach (var a in accs) L($"Cuenta: {a.Name} ({a.Id}) -> {a.File}");
            Check(accs.Count > 0 && accs.All(a => a.Name != a.Id), "Cuentas con cs2_video.txt y su nombre de Steam");
            var before = accs.ToDictionary(a => a.File, a => Hash(a.File));

            var dir = Path.Combine(Path.GetTempPath(), "rnx_video_test");
            Directory.CreateDirectory(dir);
            var copy = Path.Combine(dir, "cs2_video.txt");
            if (File.Exists(copy)) File.SetAttributes(copy, FileAttributes.Normal);
            File.Copy(accs[0].File, copy, true);
            File.SetAttributes(copy, FileAttributes.Normal);
            var orig = File.ReadAllBytes(copy);

            var map = Cs2Video.Read(copy);
            Check(map.Count >= 30 && map["setting.defaultres"].Length > 0, $"Lee {map.Count} claves (res {map["setting.defaultres"]}x{map["setting.defaultresheight"]})");
            Cs2Video.Write(copy, map.Where(k => k.Key.StartsWith("setting.")).ToDictionary(k => k.Key, k => k.Value));
            Check(File.ReadAllBytes(copy).AsSpan().SequenceEqual(orig), "Guardar sin cambios deja el archivo identico (CRLF incluido)");

            Cs2Video.BackupOnce(copy);
            Check(File.Exists(copy + ".rnxbak"), "Copia .rnxbak la primera vez");
            Cs2Video.Write(copy, Cs2Video.Preset("fps"));
            var m2 = Cs2Video.Read(copy);
            Check(Cs2Video.Preset("fps").All(kv => m2[kv.Key] == kv.Value), "Preset Maximos FPS aplicado");
            Check(m2["setting.defaultres"] == map["setting.defaultres"] && m2["VendorID"] == map["VendorID"] && m2.Count == map.Count, "El resto de claves se conserva");
            Check(File.ReadAllText(copy).Contains("\r\n") && !File.ReadAllText(copy).Replace("\r\n", "").Contains('\n'), "Sigue con saltos CRLF");

            Cs2Video.Write(copy, new Dictionary<string, string> { ["setting.nueva_clave_prueba"] = "7" });
            Check(Cs2Video.Read(copy)["setting.nueva_clave_prueba"] == "7" && File.ReadAllText(copy).TrimEnd().EndsWith("}"), "Una clave nueva entra antes de la llave final");

            Cs2Video.SetLocked(copy, true);
            Check(Cs2Video.IsLocked(copy), "Bloquear = solo lectura");
            bool threw = false;
            try { File.WriteAllText(copy, "x"); } catch (UnauthorizedAccessException) { threw = true; }
            Check(threw, "Bloqueado, nadie puede escribirlo (como CS2)");
            Cs2Video.SetLocked(copy, false);
            Check(!Cs2Video.IsLocked(copy), "Desbloquear quita el solo lectura");

            var (res, hz) = Cs2Video.DisplayModes();
            L($"Resoluciones del monitor: {res.Count} ({string.Join(", ", res.Take(6).Select(r => $"{r.W}x{r.H}"))}...) Hz: {string.Join(", ", hz)}");
            Check(res.Count > 3 && hz.Count > 0, "Resoluciones y Hz del monitor");

            // Hz exactos (DXGI): lo que CS2 guarda es la frecuencia real del modo, no la redonda
            var rates = DisplayRates.All();
            int.TryParse(map["setting.defaultres"], out var rw); int.TryParse(map["setting.defaultresheight"], out var rh);
            var here = DisplayRates.For(rw, rh, rates);
            L($"Modos DXGI: {rates.Count}; a {rw}x{rh}: {string.Join(", ", here.Select(z => (z / 1000.0).ToString("0.000")))}");
            L($"A 1920x1080: {string.Join(", ", DisplayRates.For(1920, 1080, rates).Select(z => (z / 1000.0).ToString("0.000")))}");
            Check(rates.Count > 0 && here.Count > 0, "Lee las frecuencias exactas del monitor");
            int fileMilli = (int)Math.Round(double.Parse(map["setting.refreshrate_numerator"]) * 1000 / double.Parse(map["setting.refreshrate_denominator"]));
            Check(DisplayRates.Matches(here, fileMilli), $"La de tu archivo ({fileMilli / 1000.0:0.000}) es un modo real del monitor");
            Check(!DisplayRates.Matches(here, 240000) || here.Contains(240000), "240,000 redondo no pasa por un modo real (lo que escribia RNX antes)");
            List<DisplayRates.Rate> fake = [new(1920, 1080, 240084), new(1920, 1080, 143991), new(2560, 1440, 240083), new(2560, 1440, 59951)];
            Check(string.Join(",", DisplayRates.For(1920, 1080, fake)) == "240084,143991", "Frecuencias de una resolucion");
            Check(string.Join(",", DisplayRates.For(1352, 1080, fake)) == "240083,59951", "Una resolucion estirada usa las de la nativa");
            Check(DisplayRates.Closest(DisplayRates.For(2560, 1440, fake), 240.084) == 240083, "Al cambiar de resolucion se queda con la mas parecida");
            var es = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
            Check(DisplayRates.Label(240084, es) == "240,084 Hz" && DisplayRates.Label(480168, es) == "480,168 Hz" && DisplayRates.Label(143991, es) == "143,991 Hz"
                  && DisplayRates.Label(119880, es) == "119,88 Hz" && DisplayRates.Label(60000, es) == "60 Hz", "Textos de Hz siempre exactos: 240,084 / 480,168 / 143,991 / 119,88 / 60");
            // Modos de pantalla como CS2
            var dm = Enumerable.Range(0, 3).Select(i => Cs2Video.DisplayMode(i)).Select(d => d["setting.fullscreen"] + d["setting.coop_fullscreen"] + d["setting.nowindowborder"]).ToList();
            Check(string.Join(",", dm) == "100,011,000", "Completa / completa en ventana / ventana: " + string.Join(",", dm));

            // Sincronizar: otra cuenta queda con las mismas claves
            var copy2 = Path.Combine(dir, "cs2_video_otra.txt");
            File.Copy(copy, copy2, true); File.SetAttributes(copy2, FileAttributes.Normal);
            Cs2Video.Write(copy2, Cs2Video.Preset("quality"));
            var srcMap = Cs2Video.Read(copy);
            Cs2Video.Write(copy2, srcMap);
            var dstMap = Cs2Video.Read(copy2);
            Check(srcMap.Count == dstMap.Count && srcMap.All(kv => dstMap[kv.Key] == kv.Value), "Sincronizar deja la otra cuenta igual");
            File.Delete(copy2);

            // Opciones de lanzamiento sobre COPIAS de localconfig.vdf
            foreach (var a in accs)
            {
                var lc = Cs2Launch.ConfigFile(a);
                if (lc is null) continue;
                var text = File.ReadAllText(lc);
                var cur = Cs2Launch.ReadText(text);
                L($"  {a.Name}: opciones = \"{cur}\"");
                Check(Cs2Launch.WithOptions(text, cur) == text, $"{a.Name}: guardar las mismas opciones deja el archivo identico");
                var t2 = Cs2Launch.WithOptions(text, "-console +fps_max 0 -name \"x\"")!;
                Check(Cs2Launch.ReadText(t2) == "-console +fps_max 0 -name \"x\"" && t2.Length - text.Length < 60 + cur.Length * 0 + 40, $"{a.Name}: cambiarlas solo toca esa linea");
            }
            const string vdf = "\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"Playtime\"\t\t\"5\"\n\t\t\t\t\t}\n\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n";
            var ins = Cs2Launch.WithOptions(vdf, "-novid");
            Check(ins is not null && Cs2Launch.ReadText(ins) == "-novid" && ins.Contains("\t\t\t\t\t\t\"LaunchOptions\"\t\t\"-novid\"\n\t\t\t\t\t}"), "Sin opciones, las anade dentro del bloque de CS2");
            Check(Cs2Launch.WithOptions("\"UserLocalConfigStore\"\n{\n}\n", "-x") is null, "Sin bloque de CS2 no inventa nada");
            Check(string.Join("|", Cs2Launch.Split("-novid +fps_max 0  -console")) == "-novid|+fps_max 0|-console", "Separa las opciones con sus valores");
            const string mine = "-console +mat_queue_mode 2 -high +fps_max inf -nojoy -novid -refresh 240";
            Check(!Cs2Launch.Has(mine, "+fps_max 0") && Cs2Launch.Toggle(mine, "+fps_max 0", true) == "-console +mat_queue_mode 2 -high +fps_max 0 -nojoy -novid -refresh 240",
                  "+fps_max inf no cuenta como +fps_max 0 y al pulsarlo se cambia el valor, sin duplicar");
            Check(string.Join(",", Cs2Launch.ObsoleteIn(mine + " -tickrate 128").Select(x => x.Opt)) == "-refresh 240,-tickrate 128" && Cs2Launch.ObsoleteIn(Cs2Launch.Recommended).Count == 0,
                  "Marca -refresh y las de CS:GO, nunca las recomendadas");
            Check(Cs2Launch.Remove(mine, "-refresh 240") == "-console +mat_queue_mode 2 -high +fps_max inf -nojoy -novid", "Quitar una opcion de CS:GO deja el resto igual");
            Check(Cs2Launch.Toggle("-novid +fps_max 400", "+fps_max 0", true) == "-novid +fps_max 0" && Cs2Launch.Toggle("-novid +fps_max 400", "+fps_max 0", false) == "-novid"
                  && Cs2Launch.Toggle("-novid", "-console", true) == "-novid -console", "Poner y quitar opciones respeta las demas");
            Check(Cs2Launch.Toggle("-novid +exec practica", "+exec autoexec", true) == "-novid +exec practica +exec autoexec"
                  && Cs2Launch.Toggle("+exec practica +exec autoexec", "+exec autoexec", false) == "+exec practica", "+exec autoexec no toca tus otros +exec");

            // Binds, sensibilidad y mira de una cuenta a otra (carpetas falsas): el nombre de la otra se conserva
            var srcRoot = Path.Combine(dir, "src730"); var dstRoot = Path.Combine(dir, "dst730");
            foreach (var r in new[] { srcRoot, dstRoot }) Directory.CreateDirectory(Path.Combine(r, "local", "cfg"));
            var realCfg = Path.Combine(Cs2Video.Folder730(accs[0]), "local", "cfg");
            foreach (var f in Directory.GetFiles(realCfg, "cs2_*.vcfg")) File.Copy(f, Path.Combine(srcRoot, "local", "cfg", Path.GetFileName(f)), true);
            File.WriteAllText(Path.Combine(dstRoot, "local", "cfg", "cs2_user_convars_0_slot0.vcfg"), "\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"name\"\t\t\"OtraCuenta\"\n\t}\n}\n");
            var fakeTo = new Cs2Video.Account("selftest2", "selftest2", Path.Combine(dstRoot, "local", "cfg", "cs2_video.txt"));
            if (File.Exists(Cs2Video.ConfigBackup(fakeTo))) File.Delete(Cs2Video.ConfigBackup(fakeTo));
            int ncopied = Cs2Video.CopyGameConfig(accs[0], fakeTo, srcRoot, dstRoot);
            var dstConv = File.ReadAllText(Path.Combine(dstRoot, "local", "cfg", "cs2_user_convars_0_slot0.vcfg"));
            var srcConv = File.ReadAllText(Path.Combine(srcRoot, "local", "cfg", "cs2_user_convars_0_slot0.vcfg"));
            Check(ncopied >= 3 && dstConv.Contains("\"OtraCuenta\"") && dstConv.Split('\n').Length == srcConv.Split('\n').Length, $"Copia {ncopied} archivos de juego y conserva el nombre de la otra cuenta");
            Check(File.Exists(Path.Combine(dstRoot, "local", "cfg", "cs2_machine_convars.vcfg")) && Cs2Video.HasConfigBackup(fakeTo), "Incluye mira y sensibilidad (machine_convars) y guarda lo que habia");
            File.Delete(Cs2Video.ConfigBackup(fakeTo));

            // Restaurar desde el backup: sobre una COPIA del zip y una carpeta falsa
            var realZip = Cs2Video.BackupZipOf(accs[0]);
            if (File.Exists(realZip))
            {
                var zcopy = Path.Combine(dir, "bk.zip"); File.Copy(realZip, zcopy, true);
                Check(Cs2Video.BackupDate(accs[0], zcopy) is not null, "El backup de RNX tiene la config de CS2");
                Check(Cs2Video.IsGameConfigEntry("730/local/cfg/cs2_video.txt") && Cs2Video.IsGameConfigEntry("730/remote/cs2_user_keys.vcfg")
                      && !Cs2Video.IsGameConfigEntry("730/local/cfg/cs2_user_keys_0_slot0.vcfg_lastclouded") && !Cs2Video.IsGameConfigEntry("config/localconfig.vdf"), "Restaura lo de CS2 y nunca los archivos de la nube");
                var restRoot = Path.Combine(dir, "rest730"); Directory.CreateDirectory(Path.Combine(restRoot, "local", "cfg"));
                var fakeR = new Cs2Video.Account("selftest3", "selftest3", Path.Combine(restRoot, "local", "cfg", "cs2_video.txt"));
                if (File.Exists(Cs2Video.ConfigBackup(fakeR))) File.Delete(Cs2Video.ConfigBackup(fakeR));
                int nr = Cs2Video.RestoreFromBackup(fakeR, zcopy, restRoot);
                Check(nr >= 4 && File.Exists(fakeR.File) && Cs2Video.Read(fakeR.File).ContainsKey("setting.defaultres"), $"Restaura {nr} archivos del backup");
                L($"  opciones de lanzamiento en el backup: \"{Cs2Video.BackupLaunchOptions(accs[0], zcopy)}\"");
                Check(Cs2Video.BackupLaunchOptions(accs[0], zcopy) is not null, "Lee las opciones de lanzamiento del backup");
                if (File.Exists(Cs2Video.ConfigBackup(fakeR))) File.Delete(Cs2Video.ConfigBackup(fakeR));
                File.Delete(zcopy);
            }
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            foreach (var d in new[] { "src730", "dst730", "rest730" }) if (Directory.Exists(Path.Combine(dir, d))) Directory.Delete(Path.Combine(dir, d), true);

            // Config completa de RNX sobre una COPIA de una carpeta 730 (cuenta ficticia "selftest")
            var fake730 = Path.Combine(dir, "730");
            foreach (var f in Directory.GetFiles(Cs2Video.Folder730(accs[^1]), "*", SearchOption.AllDirectories))
            {
                var d = Path.Combine(fake730, Path.GetRelativePath(Cs2Video.Folder730(accs[^1]), f));
                Directory.CreateDirectory(Path.GetDirectoryName(d)!);
                File.Copy(f, d, true);
                File.SetAttributes(d, FileAttributes.Normal);
            }
            File.SetAttributes(Path.Combine(fake730, "local", "cfg", "cs2_video.txt"), FileAttributes.ReadOnly);
            var fakeAcc = new Cs2Video.Account("selftest", "selftest", Path.Combine(fake730, "local", "cfg", "cs2_video.txt"));
            if (File.Exists(Cs2Video.ConfigBackup(fakeAcc))) File.Delete(Cs2Video.ConfigBackup(fakeAcc));
            var keysBefore = File.ReadAllBytes(Path.Combine(fake730, "local", "cfg", "cs2_user_keys_0_slot0.vcfg"));
            int napplied = Cs2Video.ApplyRnxConfig(fakeAcc, fake730);
            Check(napplied == 9, $"Config de RNX aplicada ({napplied} archivos)");
            string Hand() => File.ReadAllText(Path.Combine(fake730, "local", "cfg", "cs2_user_convars_0_slot0.vcfg")) + File.ReadAllText(Path.Combine(fake730, "remote", "cs2_user_convars.vcfg"));
            Check(System.Text.RegularExpressions.Regex.Matches(Hand(), "\"cl_prefer_lefthanded\"\\s+\"true\"").Count == 2, "Config de RNX con la izquierda (como viene)");
            Check(Cs2Video.Read(Path.Combine(fake730, "local", "cfg", "cs2_video.txt")).GetValueOrDefault("setting.fullscreen_min_on_focus_loss") == "0"
                  && Cs2Video.Presets.All(p => Cs2Video.Preset(p)["setting.fullscreen_min_on_focus_loss"] == "0"), "Minimizar al perder el foco a 0 en la config de RNX y en los perfiles");
            Cs2Video.ApplyRnxConfig(fakeAcc, fake730, leftHanded: false);
            Check(System.Text.RegularExpressions.Regex.Matches(Hand(), "\"cl_prefer_lefthanded\"\\s+\"false\"").Count == 2, "Config de RNX con la derecha si se elige");
            Check(!Cs2Video.IsLocked(fakeAcc.File), "cs2_video.txt queda SIN solo lectura");
            var conv = File.ReadAllText(Path.Combine(fake730, "local", "cfg", "cs2_user_convars_0_slot0.vcfg"));
            var keys = File.ReadAllText(Path.Combine(fake730, "local", "cfg", "cs2_user_keys_0_slot0.vcfg"));
            Check(!conv.Contains("\"name\"") && !keys.Contains("\"F6\"") && keys.Contains("+jump"), "Sin nombre ni bind F6, con el resto de binds");
            Check(File.Exists(Path.Combine(fake730, "remotecache.vdf")) && Cs2Video.HasConfigBackup(fakeAcc), "No toca remotecache.vdf y guarda la config anterior");
            int nrest = Cs2Video.RestoreConfig(fakeAcc, fake730);
            Check(File.ReadAllBytes(Path.Combine(fake730, "local", "cfg", "cs2_user_keys_0_slot0.vcfg")).AsSpan().SequenceEqual(keysBefore) && !Cs2Video.HasConfigBackup(fakeAcc), $"Restaurar devuelve la config anterior exacta ({nrest} archivos)");
            // ---------- Mira: codigos de prueba de csgo-sharecode (MIT) ----------
            var x1 = Crosshair.Decode("CSvbPubOq37zTGqtsPTP5QTrp5CB4xFXiKRLfzJsm49ZRe");
            Check(x1.Style == 2 && x1.Dot && !x1.Recoil && x1.R == 255 && x1.G == 0 && x1.A == 255 && x1.OA == 255 && x1.Length == 5 && x1.Thickness == 1
                  && x1.Spread == 181 && x1.SplitDist == 3 && x1.Inner == 1 && x1.Outer == 0.35 && x1.Ratio == 0 && x1.ScreenHeight == 768 && x1.ScopeDot == 1 && !x1.ScopeUseColor,
                  "Mira: lee un codigo CS... de CS2 con todos sus valores");
            Check(x1.Encode() == "CSvbPubOq37zTGqtsPTP5QTrp5CB4xFXiKRLfzJsm49ZRe", "Mira: vuelve a crear exactamente el mismo codigo");
            Check(Crosshair.Decode("CSoYQNXCQtL5b44fPZKwPPZZCUpsywopyvJW3koh75uFih").ScopeUseColor, "Mira: color de la mira en el punto del visor");
            Check(Crosshair.Decode("CSDfPcMpj4e9NRxx6SGiVoFCHzYRYGmb34WHpbYHy6E6id").Gap == 3840, "Mira: separacion maxima (3840)");
            var x3 = Crosshair.Decode("CSGO-hLbCn-69VT6-Bok83-9MOqW-SWzwQ");
            Check(x3.Style == 4 && x3.R == 50 && x3.G == 250 && x3.B == 50 && x3.Gap == 4 && x3.Length == 8 && x3.Thickness == 2 && x3.Outline == 0 && x3.ScreenHeight == 1080, "Mira: lee un codigo CSGO- antiguo");
            var x4 = Crosshair.Decode("CSGO-sP6xU-TSyN9-sZcO5-2D48M-UppkP");
            Check(x4.Style == 2 && x4.Recoil && x4.Dot && x4.R == 255 && x4.Thickness == 1 && x4.Length == 5 && x4.ScreenHeight == 768, "Mira: lee un codigo CSGO- con contorno nuevo");
            Check(Crosshair.Decode(x3.Encode()) == x3 with { ScopeDot = 1 }, "Mira: un codigo antiguo se pasa al formato nuevo sin perder nada");
            bool Bad(string c) { try { Crosshair.Decode(c); return false; } catch (FormatException) { return true; } }
            Check(Bad("CSGO-12345-12345-12345-12345-12345") && Bad("CSGO-11111-22222-33333-44444-55555") && Bad("hola") && Bad(""), "Mira: los codigos no validos se rechazan");

            // ---------- Mira, teclas y deshacer sobre la cuenta de prueba ----------
            var convF = Path.Combine(fake730, "local", "cfg", "cs2_user_convars_0_slot0.vcfg");
            var keysF = Path.Combine(fake730, "local", "cfg", "cs2_user_keys_0_slot0.vcfg");
            var convBefore = File.ReadAllBytes(convF);
            var myX = Crosshair.Read(fake730);
            L($"Tu mira: {myX.Encode()} (estilo {myX.Style}, tamano {myX.Length}, grosor {myX.Thickness}, separacion {myX.Gap})");
            Check(Crosshair.Decode(myX.Encode()) == myX, "Mira: tu mira pasa a codigo y vuelve igual");
            (x1 with { R = 0, G = 255, B = 255 }).Apply(fakeAcc, fake730);
            var got = Crosshair.Read(fake730);
            var convText = File.ReadAllText(convF);
            Check(got.Style == 2 && got.G == 255 && got.B == 255 && Crosshair.Read(fake730) == Crosshair.FromConvars(Cs2Cfg.ReadMap(Path.Combine(fake730, "remote", "cs2_user_convars.vcfg"), "convars")),
                  "Mira: se pone en los dos archivos de la cuenta");
            Check(convText.Contains("\r\n") && !convText.Replace("\r\n", "").Contains('\n') && convText.Contains("\"zoom_sensitivity_ratio\"") && convText.Contains("\"cl_prefer_lefthanded\""),
                  "Mira: mantiene CRLF y el resto de ajustes");

            var defF = Cs2Binds.DefaultsFile();
            Check(defF is not null, "Teclas: encuentra las de fabrica de CS2 (user_keys_default.vcfg)");
            if (defF is not null)
            {
                var defs = Cs2Binds.Defaults(defF);
                var eff = Cs2Binds.Effective(defs, Cs2Binds.UserChanges(fake730));
                Check(defs.Count > 40 && eff.GetValueOrDefault("w") == "+forward" && eff.ContainsKey("MOUSE1"), $"Teclas: fabrica + las tuyas ({eff.Count} teclas con accion)");
                Check(Cs2Binds.Diff(defs, Cs2Binds.UserChanges(fake730), eff).Count == 0, "Teclas: sin tocar nada no cambia nada");
                var want = new Dictionary<string, string>(eff, StringComparer.OrdinalIgnoreCase) { ["MOUSE5"] = "r_cleardecals" };
                want.Remove("g");
                var wKey = eff.First(p => defs.TryGetValue(p.Key, out var dv) && dv == p.Value && p.Key != "g").Key;
                Cs2Binds.Save(fakeAcc, want, defF, fake730);
                var uc = Cs2Binds.UserChanges(fake730);
                Check(uc.GetValueOrDefault("MOUSE5") == "r_cleardecals" && uc.GetValueOrDefault("g") == Cs2Binds.Unbound && !uc.ContainsKey(wKey), "Teclas: guarda solo lo distinto y deja sin accion la que se quita");
                Check(Cs2Binds.Effective(defs, uc).Count == want.Count && !Cs2Binds.Effective(defs, uc).ContainsKey("g"), "Teclas: al leer de nuevo sale exactamente lo guardado");
                want["g"] = defs["g"];
                Cs2Binds.Save(fakeAcc, want, defF, fake730);
                Check(!Cs2Binds.UserChanges(fake730).ContainsKey("g"), "Teclas: volver a la de fabrica quita la linea");
            }
            using (var z = System.IO.Compression.ZipFile.OpenRead(Cs2Video.ConfigBackup(fakeAcc)))
                Check(z.Entries.Any(e => e.FullName.EndsWith("cs2_user_convars_0_slot0.vcfg")) && z.Entries.Any(e => e.FullName.EndsWith("cs2_user_keys_0_slot0.vcfg")),
                      "Deshacer: la copia guarda la mira y tambien las teclas tocadas despues");
            Cs2Video.RestoreConfig(fakeAcc, fake730);
            Check(File.ReadAllBytes(convF).AsSpan().SequenceEqual(convBefore) && File.ReadAllBytes(keysF).AsSpan().SequenceEqual(keysBefore), "Deshacer: devuelve mira y teclas exactas");

            // ---------- autoexec (en una carpeta de prueba) ----------
            var ax = Path.Combine(dir, "autoexec.cfg");
            Cs2Autoexec.Save("fps_max 0\ncl_showfps 1\n", ax);
            Check(File.ReadAllText(ax) == "fps_max 0\r\ncl_showfps 1\r\n" && Cs2Autoexec.Read(ax) == "fps_max 0\ncl_showfps 1", "Autoexec: guarda con CRLF y se lee igual");
            Cs2Autoexec.Save("  ", ax);
            Check(!File.Exists(ax), "Autoexec: vacio = se borra el archivo");

            foreach (var f in Directory.GetFiles(fake730, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(fake730, true);

            foreach (var f in new[] { copy, copy + ".rnxbak" }) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
            Directory.Delete(dir);
            Check(accs.All(a => Hash(a.File) == before[a.File]), "Tus cs2_video.txt originales siguen identicos y bloqueados como estaban");
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); ok = false; }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-fonts: Font Manager sobre una COPIA de game\csgo\panorama\fonts.</summary>
    public static async Task FontsAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        bool ok = true;
        void Check(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }
        var undoDir = Path.Combine(AppPaths.Root, "undo");
        var undoBak = undoDir + ".selftest";
        if (Directory.Exists(undoDir)) { if (Directory.Exists(undoBak)) Directory.Delete(undoBak, true); Directory.Move(undoDir, undoBak); }
        try
        {
            Loc.Set("es");
            var real = Cs2Fonts.GameFontsDir();
            L("Carpeta real: " + real);
            Check(real is not null && real.EndsWith(Path.Combine("game", "csgo", "panorama", "fonts")), "Encuentra game/csgo/panorama/fonts de CS2");
            var realConf = Path.Combine(real!, "fonts.conf");
            var before = File.ReadAllBytes(realConf);
            var st0 = Cs2Fonts.Read(real!);
            L($"Estado real: custom={st0.Custom} familia={st0.Family} tamano={st0.Size} archivos={string.Join(",", st0.FontFiles)}");
            Check(st0.Custom && st0.Family == "Bebas Neue" && Math.Abs(st0.Size - 0.95) < 0.001, "Detecta tu Bebas Neue al 95 %");

            var dir = Path.Combine(Path.GetTempPath(), "rnx_fonts_test");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            File.Copy(realConf, Path.Combine(dir, "fonts.conf"));
            File.Copy(Path.Combine(real!, "BebasNeue-Regular.ttf"), Path.Combine(dir, "BebasNeue-Regular.ttf"));
            File.WriteAllText(Path.Combine(dir, "notosans-regular.ttf"), "valve");

            var rnx = Cs2Fonts.RnxFont();
            Check(rnx is not null && rnx.Family == "Bebas Neue", "Fuente de RNX incluida: " + rnx?.Family);
            Cs2Fonts.Apply(dir, rnx!, 0.95);
            var gen = File.ReadAllText(Path.Combine(dir, "fonts.conf")).Replace("\r\n", "\n");
            var mine = string.Join("\n", System.Text.Encoding.UTF8.GetString(before).Replace("\r\n", "\n").Split('\n').Where(l => !l.Contains("RNX Cache Cleaner: custom font")));
            var genNoMarker = string.Join("\n", gen.Split('\n').Where(l => !l.Contains("RNX Cache Cleaner: custom font")));
            Check(genNoMarker == mine, "Con Bebas al 95 % genera exactamente tu fonts.conf (mas una linea de marca)");

            // Aplicar otra vez la misma fuente aunque el archivo este abierto (como lo tenia CS2 o la vista previa)
            var bebasDest = Path.Combine(dir, "BebasNeue-Regular.ttf");
            using (var fs = new FileStream(bebasDest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var mmf = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateFromFile(fs, null, 0, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read, HandleInheritability.None, true))
            using (mmf.CreateViewAccessor(0, 0, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read))
            {
                bool okAgain = true;
                try { Cs2Fonts.Apply(dir, rnx!, 0.95); } catch (Exception ex) { okAgain = false; L("  " + ex.Message); }
                Check(okAgain, "Volver a poner la misma fuente con el archivo abierto no falla (antes: 'user-mapped section open')");
            }
            // CS2 la pierde: se avisa
            File.Delete(bebasDest);
            Check(Cs2Fonts.Read(dir).Missing, "Si CS2 pierde la fuente, RNX lo detecta");
            Cs2Fonts.Apply(dir, rnx!, 0.95);
            Check(File.Exists(bebasDest) && !Cs2Fonts.Read(dir).Missing, "Y aplicarla otra vez la devuelve");
            // Vista previa: RNX no deja abierto el archivo de CS2 y no falla si lo borran
            var prevDir = Path.Combine(dir, "prev"); Directory.CreateDirectory(prevDir);
            var prevFile = Path.Combine(prevDir, "BebasNeue-Regular.ttf");
            File.Copy(rnx!.Path, prevFile, true);
            var ff = Cs2Fonts.Preview(new(prevFile, "Bebas Neue"));
            var tb = new System.Windows.Controls.TextBlock { Text = "AK-47 $4700", FontFamily = ff };
            tb.Measure(new System.Windows.Size(500, 100));
            bool deleted = true;
            try { File.Delete(prevFile); } catch { deleted = false; }
            Check(ff is not null && deleted, "La vista previa no bloquea el archivo: se puede borrar");
            bool drawOk = true;
            try { var tb2 = new System.Windows.Controls.TextBlock { Text = "AK-47 $4700 0123", FontFamily = ff, FontSize = 31 }; tb2.Measure(new System.Windows.Size(500, 100)); }
            catch (Exception ex) { drawOk = false; L("  " + ex.Message); }
            Check(drawOk, "Y se sigue dibujando aunque el archivo ya no exista (antes: miles de errores)");

            var installed = Cs2Fonts.Installed();
            L($"Fuentes instaladas: {installed.Count} (p. ej. {string.Join(", ", installed.Take(5).Select(f => f.Family))})");
            var arial = installed.FirstOrDefault(f => f.Family == "Arial");
            Check(installed.Count > 20 && arial is not null, "Lista las fuentes de Windows (Arial: " + arial?.Path + ")");
            Cs2Fonts.Apply(dir, arial!, 1.0);
            var st = Cs2Fonts.Read(dir);
            Check(st.Custom && st.ByRnx && st.Family == "Arial" && Math.Abs(st.Size - 1.0) < 0.001, "Cambiar a Arial al 100 %");
            Check(!File.Exists(Path.Combine(dir, "BebasNeue-Regular.ttf")) && File.Exists(Path.Combine(dir, Path.GetFileName(arial!.Path))), "Quita la fuente anterior y copia la nueva");
            Cs2Fonts.RestoreOriginal(dir);
            Check(!File.Exists(Path.Combine(dir, "fonts.conf")) && !File.Exists(Path.Combine(dir, Path.GetFileName(arial!.Path))) && !Cs2Fonts.Read(dir).Custom, "Volver a la original quita fonts.conf y la fuente");
            Check(File.Exists(Path.Combine(dir, "notosans-regular.ttf")), "Nunca borra las fuentes de Valve");
            Directory.Delete(dir, true);
            Check(File.ReadAllBytes(realConf).AsSpan().SequenceEqual(before) && File.Exists(Path.Combine(real!, "BebasNeue-Regular.ttf")), "Tu CS2 real sigue intacto");
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); ok = false; }
        finally
        {
            try { if (Directory.Exists(undoDir)) Directory.Delete(undoDir, true); } catch { }
            if (Directory.Exists(undoBak)) Directory.Move(undoBak, undoDir);
        }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-res: lee el registro real; escribe solo en HKCU\Software\RNX_selftest.</summary>
    public static async Task ResAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        bool ok = true;
        void Check(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }
        const string TestKey = @"Software\RNX_selftest";
        try
        {
            Loc.Set("es");
            var gpus = CustomRes.Gpus();
            foreach (var g in gpus) L($"GPU: {g.Name} ({g.Vendor}) -> {g.DriverKey}");
            Check(gpus.Count > 0 && gpus[0].Vendor == CustomRes.Vendor.Nvidia, "Detecta la grafica NVIDIA y su clave de driver");
            var real = CustomRes.Read(gpus[0]);
            L("Tu lista real: " + string.Join(" ", real));
            Check(real.Contains(new CustomRes.Res(1352, 1080)), "Lee tu 1352x1080 creada con SRE");
            Check(CustomRes.HasBackup(gpus[0]), "Detecta la copia del driver (NV_Modes.bak)");
            var (modes, _) = Cs2Video.DisplayModes();
            L("Windows ofrece 1352x1080: " + modes.Contains((1352, 1080)));

            // --- NVIDIA sobre una copia en HKCU
            using (var src = CustomRes.Open(gpus[0], false)!)
            {
                Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
                using var k = Registry.CurrentUser.CreateSubKey(TestKey);
                var origBak = (string[])src.GetValue("NV_Modes.bak")!;
                k.SetValue("NV_Modes", origBak, RegistryValueKind.MultiString);   // estado "de fabrica" del driver
                var fab = CustomRes.ReadNvidia(k);
                L("Lista de fabrica: " + string.Join(" ", fab));
                Check(fab.Count > 10 && !fab.Contains(new CustomRes.Res(1352, 1080)), "Lee la lista de fabrica del driver");
                var withNew = fab.Append(new CustomRes.Res(1352, 1080)).Append(new CustomRes.Res(1176, 664)).ToList();
                CustomRes.WriteNvidia(k, withNew);
                var nv = ((string[])k.GetValue("NV_Modes")!)[0];
                L("NV_Modes escrito: " + nv);
                Check(nv.StartsWith("{*}SHV ") && nv.EndsWith("=1") && nv.Contains(" 1352x1080 ") && nv.Contains(" 1176x664"), "Formato NV_Modes como SRE");
                Check(((string[])k.GetValue("NV_Modes.bak")!).SequenceEqual(origBak), "Guarda la lista original en NV_Modes.bak");
                var mine = ((string[])src.GetValue("NV_Modes")!)[0];
                CustomRes.WriteNvidia(k, CustomRes.ReadNvidia(k).Where(r => r != new CustomRes.Res(1176, 664)));
                Check(((string[])k.GetValue("NV_Modes")!)[0] == mine, "Con tu misma lista genera exactamente tu NV_Modes de SRE");
                Check(CustomRes.RestoreNvidia(k) && ((string[])k.GetValue("NV_Modes")!).SequenceEqual(origBak) && k.GetValue("NV_Modes.bak") is null, "Restaurar deja el driver como venia");
            }

            // --- AMD simulado
            using (var k = Registry.CurrentUser.CreateSubKey(TestKey + @"\amd"))
            {
                var def = CustomRes.ReadAmd(k);
                Check(def.Count == 32, "AMD: sin valores = 32 resoluciones de fabrica");
                CustomRes.WriteAmd(k, def.Where(r => r != new CustomRes.Res(1280, 720)).Append(new CustomRes.Res(1352, 1080)));
                var a = CustomRes.ReadAmd(k);
                Check(a.Contains(new CustomRes.Res(1352, 1080)) && !a.Contains(new CustomRes.Res(1280, 720)) && a.Count == 32, "AMD: anade 1352x1080 y restringe 1280x720");
                var bcd = (byte[])k.GetValue("DALNonStandardModesBCD1")!;
                Check(bcd.Length == 8 && bcd[0] == 0x13 && bcd[1] == 0x52 && bcd[2] == 0x10 && bcd[3] == 0x80, "AMD: BCD 13 52 10 80");
                Check(CustomRes.RestoreAmd(k) && CustomRes.ReadAmd(k).Count == 32 && k.GetValue("DALNonStandardModesBCD1") is null, "AMD: restaurar vuelve a fabrica");
            }
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); ok = false; }
        finally { Registry.CurrentUser.DeleteSubKeyTree(TestKey, false); }
        L("Clave de pruebas borrada: " + (Registry.CurrentUser.OpenSubKey(TestKey) is null));
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-vibrance: lee el color y "aplica" el mismo nivel (no cambia nada visible).</summary>
    public static async Task VibranceAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        bool ok = true;
        void Check(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }
        try
        {
            Loc.Set("es");
            var d = VibranceEngine.DetectDriver();
            Check(d is not null && d.Vendor == "NVIDIA", "Driver de color: " + d?.Vendor);
            var cur = d!.Get();
            L($"Color actual: {cur} % (rango {d.MinPercent}-{d.MaxPercent})");
            Check(cur is >= 50 and <= 100, "Lee el color actual");
            Check(d.Set(cur!.Value, primaryOnly: false), "Aplicar el mismo nivel en todas las pantallas");
            Check(d.Set(cur.Value, primaryOnly: true), "Aplicar el mismo nivel solo en la principal");
            Check(d.Get() == cur, "El color sigue igual que antes");
            Check(NvidiaVibrance.ToPercent(44) == 85 && NvidiaVibrance.ToLevel(85) == 44 && NvidiaVibrance.ToLevel(100) == 63 && NvidiaVibrance.ToLevel(50) == 0, "Conversion % <-> nivel como vibranceGUI (44 = 85 %)");

            var (list, winPct, primary) = VibranceEngine.ImportVibranceGui(true);
            foreach (var p in list) L($"  vibranceGUI: {p.Name} {p.Percent} % res={p.ChangeResolution} {p.Width}x{p.Height}@{p.Hz} -> {p.Path}");
            Check(list.Count == 5 && list.First(p => p.Name == "cs2").Percent == 85 && list.First(p => p.Name == "RustClient").Percent == 100, "Importa tus 5 juegos de vibranceGUI (CS2 85 %, Rust 100 %)");
            Check(winPct == 50 && primary == false, "Importa Windows 50 % y todas las pantallas");

            var s1 = new Settings { Language = "de", Palette = "oceano", VibranceEnabled = true, VibranceProfiles = list, ShaderPath = @"X:
oiaja" };
            var json = s1.ExportPortable();
            var s2 = new Settings();
            var shaderBefore = s2.ShaderPath;
            s2.ImportPortable(json);
            Check(s2.Language == "de" && s2.Palette == "oceano" && s2.VibranceEnabled && s2.VibranceProfiles.Count == 5 && s2.VibranceProfiles[1].Percent == list[1].Percent, "Exportar/importar la config portable");
            Check(s2.ShaderPath == shaderBefore && !json.Contains("ShaderPath") && !json.Contains("PowerPlanHash"), "Lo que depende del PC no viaja");

            var eng = VibranceEngine.Create(s1)!;
            eng.Start();
            Check(eng.Running, "Observador arrancado (SetWinEventHook)");
            eng.Stop();
            Check(!eng.Running && d.Get() == cur, "Observador parado y el color igual");
            eng.Dispose();
            d.Dispose();
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); ok = false; }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>
    /// --selftest-wintweaks: copia el estado real del registro a HKCU\Software\RNX_selftest_wt, aplica y deshace
    /// cada ajuste ahi (el sistema real solo se lee) y lee en modo lectura servicios, tareas, apps e inicio reales.
    /// </summary>
    public static async Task WinTweaksAsync(string reportPath)
    {
        var sb = new StringBuilder();
        bool ok = true;
        void L(string s) { sb.AppendLine(s); }
        void C(bool cond, string what) { L((cond ? "OK   " : "FALLO ") + what); ok &= cond; }
        const string Sandbox = @"Software\RNX_selftest_wt";
        try
        {
            // 1) Estado REAL (solo lectura)
            WinTweaks.TestRoot = null;
            var real = WinTweaks.Visible.ToList();
            L($"ajustes visibles en este PC: {real.Count} de {WinTweaks.All.Count} (GPU: {string.Join(", ", WinTweaks.GpuKeys().Select(g => g.Vendor))})");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var applied = real.Where(WinTweaks.IsApplied).Select(t => t.Id).ToList();
            L($"estado real leido en {sw.ElapsedMilliseconds} ms; ya aplicados: {(applied.Count == 0 ? "ninguno" : string.Join(", ", applied))}");
            C(WinTweaks.ServiceList().Count > 200, $"lista de servicios embebida: {WinTweaks.ServiceList().Count}");

            // Copia del estado real de cada operacion de registro/servicio a la rama aislada
            var seed = new List<(WinTweaks.Op Op, string? Value)>();
            foreach (var t in WinTweaks.All) foreach (var o in t.Ops()) if (o.Testable) { try { seed.Add((o, o.Capture())); } catch { } }
            Registry.CurrentUser.DeleteSubKeyTree(Sandbox, false);
            WinTweaks.TestRoot = Sandbox;
            foreach (var (o, v) in seed) if (v is not null) o.Restore(v);
            L($"rama aislada sembrada con {seed.Count(x => x.Value is not null)} valores reales");

            // 2) Aplicar y deshacer cada ajuste en la rama aislada
            foreach (var t in WinTweaks.All)
            {
                var ops = t.Ops().Where(o => o.Testable && o.Exists).ToList();
                if (ops.Count == 0) { L($"--   {t.Id}: sin operaciones de registro (tareas/energia), no se prueba aqui"); continue; }
                var before = ops.ToDictionary(o => o.Key, o => o.Capture());
                var r = WinTweaks.Apply(t);
                bool on = WinTweaks.IsApplied(t);
                var u = WinTweaks.Undo(t);
                var after = ops.ToDictionary(o => o.Key, o => o.Capture());
                var diff = before.Where(kv => after[kv.Key] != kv.Value).Select(kv => kv.Key).ToList();
                C(r.Failed == 0 && on && u.Failed == 0 && diff.Count == 0 && !WinTweaks.CanUndo(t),
                  $"{t.Id} [{t.Risk}]: {ops.Count} valores, aplicado={on}, deshecho exacto={diff.Count == 0}{(diff.Count > 0 ? " -> " + string.Join("; ", diff.Take(3)) : "")}{(r.FirstError is { } e ? " ERR " + e : "")}");
            }

            // 2b) Cambio de version: lo aplicado con RNX 5.6.7 se deshace entero aunque el ajuste tenga ahora otros valores
            var undoFile = Path.Combine(AppPaths.Root, "undo", "wintweaks_selftest.json");
            string? Val(string key, string name) { using var k = Registry.CurrentUser.OpenSubKey(Sandbox + @"\" + key); return k?.GetValue(name)?.ToString(); }
            void Put(string key, string name, int v) { using var k = Registry.CurrentUser.CreateSubKey(Sandbox + @"\" + key); k.SetValue(name, v, RegistryValueKind.DWord); }
            const string Usb = @"HKLM\SYSTEM\CurrentControlSet\Control\USB\AutomaticSurpriseRemoval", Thr = @"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", Wu = @"HKLM\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
            Put(Usb, "AttemptRecoveryFromUsbPowerDrain", 0); Put(Thr, "PowerThrottlingOff", 1); Put(Wu, "FlightSettingsMaxPauseDays", -1);
            File.WriteAllText(undoFile, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, Dictionary<string, string?>>
            {
                ["throttling"] = new() { [$"reg:{Usb}|AttemptRecoveryFromUsbPowerDrain"] = "4|1", [$"reg:{Thr}|PowerThrottlingOff"] = null },
                ["wupause"] = new() { [$"reg:{Wu}|FlightSettingsMaxPauseDays"] = "4|35" },
            }));
            var thr = WinTweaks.All.First(t => t.Id == "throttling"); var wu = WinTweaks.All.First(t => t.Id == "wupause");
            C(WinTweaks.IsApplied(thr) && WinTweaks.Undo(thr).Failed == 0 && Val(Usb, "AttemptRecoveryFromUsbPowerDrain") == "1" && Val(Thr, "PowerThrottlingOff") is null, "deshacer lo aplicado con 5.6.7, incluido el valor USB que ya no forma parte");
            WinTweaks.FixOldValues();
            C(Val(Wu, "FlightSettingsMaxPauseDays") == "3640", "pausa de Windows Update: 0xFFFFFFFF corregido a 3640");
            C(WinTweaks.Undo(wu).Failed == 0 && Val(Wu, "FlightSettingsMaxPauseDays") == "35", "y al deshacerla vuelve el valor original (35)");
            Put(Wu, "FlightSettingsMaxPauseDays", -1); WinTweaks.FixOldValues();
            C(Val(Wu, "FlightSettingsMaxPauseDays") == "-1", "si no lo aplico RNX, no se toca");
            const string Svc = @"HKLM\SYSTEM\CurrentControlSet\Services\";
            Put(Svc + "edgeupdate", "Start", 4); Put(Svc + "edgeupdatem", "Start", 2);
            var eb = WinTweaks.All.First(t => t.Id == "edgebg"); WinTweaks.Apply(eb);
            C(Val(Svc + "edgeupdate", "Start") == "4" && Val(Svc + "edgeupdatem", "Start") == "3", "servicios: uno desactivado no se reactiva; uno automatico pasa a manual");
            WinTweaks.Undo(eb);

            // 3) Herramientas (solo lectura)
            WinTweaks.TestRoot = null;
            var st = StartupApps.List();
            L($"inicio: {st.Count} programas ({st.Count(e => e.Enabled)} activos): {string.Join(", ", st.Take(8).Select(e => e.Name + (e.Enabled ? "" : " [off]")))}");
            var tk = ThirdPartyTasks.List();
            C(!tk.Any(i => i.Name.StartsWith("RNX", StringComparison.OrdinalIgnoreCase)), $"tareas de terceros: {tk.Count}, ninguna RNX listada");
            L("  " + string.Join(", ", tk.Take(10).Select(i => i.Name + (i.Enabled ? "" : " [off]"))));
            var apps = await AppxApps.ListAsync(CancellationToken.None);
            C(apps.Count > 0, $"apps: {apps.Count} (seguras {apps.Count(a => a.Risk == TweakRisk.Safe)}, precaucion {apps.Count(a => a.Risk == TweakRisk.Moderate)}, otras {apps.Count(a => a.Risk is null)})");
            L("  seguras: " + string.Join(", ", apps.Where(a => a.Risk == TweakRisk.Safe).Select(a => a.Name)));
        }
        catch (Exception ex) { L("FALLO excepcion: " + ex); ok = false; }
        finally
        {
            WinTweaks.TestRoot = Sandbox;
            try { File.Delete(Path.Combine(AppPaths.Root, "undo", "wintweaks_selftest.json")); } catch { }
            WinTweaks.TestRoot = null;
            Registry.CurrentUser.DeleteSubKeyTree(Sandbox, false);
            L("limpieza: rama aislada borrada = " + (Registry.CurrentUser.OpenSubKey(Sandbox) is null));
        }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-activation: TOTP (vector RFC 6238), ventana de 1 minuto, bloqueo y firma en el registro. Deja el registro como estaba.</summary>
    public static async Task ActivationAsync(string reportPath)
    {
        var sb = new StringBuilder();
        bool ok = true;
        void C(bool cond, string what) { sb.AppendLine((cond ? "OK   " : "FALLO ") + what); ok &= cond; }
        var before = Activation.StoredRaw();
        try
        {
            var rfc = Encoding.ASCII.GetBytes("12345678901234567890");
            C(Activation.Totp(rfc, 59 / 30) == "287082" && Activation.Totp(rfc, 1111111109 / 30) == "081804", "algoritmo TOTP = RFC 6238 (vectores oficiales)");
            C(Activation.Available, "secreto embebido en esta compilacion");
            var sec = Activation.SecretForTest()!;
            var now = DateTimeOffset.UtcNow;
            long step = now.ToUnixTimeSeconds() / 30;
            C(Activation.Verify(sec, Activation.Totp(sec, step), now), "codigo actual: valido");
            C(Activation.Verify(sec, Activation.Totp(sec, step - 1), now), "codigo anterior (menos de 1 min): valido");
            C(!Activation.Verify(sec, Activation.Totp(sec, step - 4), now), "codigo de hace 2 min: rechazado");
            C(!Activation.Verify(sec, Activation.Totp(sec, step + 2), now), "codigo futuro: rechazado");

            Activation.Remove();
            C(!Activation.IsActivated(), "sin la clave en el registro: no activado");
            Activation.SetRaw("1");
            C(!Activation.IsActivated(), "valor escrito a mano (\"1\"): no activado");
            Activation.SetRaw(Convert.ToBase64String(new byte[32]));
            C(!Activation.IsActivated(), "firma falsa / de otro PC: no activado");
            Activation.Remove();

            int wrong = 0;
            for (int i = 0; i < 5; i++) if (Activation.TryActivate("000000") == Activation.Result.Wrong) wrong++;
            var locked = Activation.TryActivate(Activation.Totp(sec, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30));
            C(wrong >= 4 && locked == Activation.Result.Locked && !Activation.IsActivated(), $"5 fallos: bloqueado {Activation.LockSeconds} s (ni el codigo correcto entra)");

            var t = typeof(Activation);
            t.GetField("_lockedUntil", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, DateTime.MinValue);
            var r = Activation.TryActivate(Activation.Totp(sec, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30));
            C(r == Activation.Result.Ok && Activation.IsActivated(), "codigo correcto: activado y firma guardada en HKLM");
        }
        catch (Exception ex) { C(false, "excepcion: " + ex); }
        finally { Activation.SetRaw(before); }
        sb.AppendLine("registro restaurado: " + (Activation.StoredRaw() == before ? (before is null ? "sin activar (como estaba)" : "igual que antes") : "DISTINTO"));
        sb.AppendLine(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-pcdrivers: solo lectura. Dispositivos, Windows Update, Catalogo y componentes de winget.</summary>
    public static async Task PcDriversAsync(string reportPath)
    {
        var sb = new StringBuilder();
        bool ok = true;
        void L(string s) => sb.AppendLine(s);
        void C(bool c, string w) { L((c ? "OK   " : "FALLO ") + w); ok &= c; }
        try
        {
            var sw = Stopwatch.StartNew();
            var devs = await Task.Run(PcDrivers.Devices);
            C(devs.Count > 20, $"dispositivos: {devs.Count} en {sw.ElapsedMilliseconds} ms; con NVIDIA: {devs.Count(d => PcDrivers.IsNvidia(d.Name + d.Provider))}");
            foreach (var g in devs.GroupBy(d => d.Class).OrderByDescending(g => g.Count()).Take(12)) L($"   {g.Key}: {g.Count()}");
            var eth = devs.FirstOrDefault(d => d.Name.Contains("I219"));
            L($"   ethernet: {eth?.Name} {eth?.Version} {eth?.Date:yyyy-MM-dd} ids={eth?.HardwareIds.Length}");
            sw.Restart();
            var wu = await Task.Run(() => PcDrivers.WindowsUpdate(devs));
            C(true, $"Windows Update: {wu.Count} en {sw.ElapsedMilliseconds} ms");
            foreach (var u in wu) L($"   {u.DeviceName} | {u.Current} -> {u.NewVersion} | {u.Title}");
            sw.Restart();
            var cat = await PcDrivers.CatalogAsync(devs, null, CancellationToken.None);
            C(true, $"Catalogo: {cat.Count} mas nuevos en {sw.ElapsedMilliseconds} ms");
            foreach (var u in cat) L($"   {u.DeviceName} [{u.Class}] | {u.Current} -> {u.NewVersion} ({u.NewDate:yyyy-MM-dd}) | {u.Title}");
            sw.Restart();
            var (comps, progs) = await PcDrivers.UpgradesAsync(CancellationToken.None);
            C(true, $"programas: {progs.Count}");
            C(comps.Any(c => c.Id.StartsWith("Oracle.Java", StringComparison.OrdinalIgnoreCase)), $"componentes: {comps.Count} en {sw.ElapsedMilliseconds} ms");
            foreach (var c in comps) L($"   {c.Name} | {c.Id} | {c.Current} -> {c.Available}");
        }
        catch (Exception ex) { L("FALLO excepcion: " + ex); ok = false; }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-nvdriver: busca, descarga, descomprime y filtra el driver (NO instala nada) y lo borra al terminar.</summary>
    public static async Task NvDriverAsync(string reportPath)
    {
        var sb = new StringBuilder();
        bool ok = true;
        void L(string s) { sb.AppendLine(s); }
        void C(bool cond, string what) { L((cond ? "OK   " : "FALLO ") + what); ok &= cond; }
        try
        {
            var gpu = NvidiaDriver.Detect();
            C(gpu is not null, $"grafica: {gpu?.Name} driver {gpu?.InstalledVersion}");
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(40));
            var grd = await NvidiaDriver.LookupAsync(gpu!, false, cts.Token);
            var studio = await NvidiaDriver.LookupAsync(gpu!, true, cts.Token);
            C(grd.Count > 0, $"Game Ready: {string.Join(", ", grd.Take(5).Select(r => r.Version + " " + r.Date.ToString("yyyy-MM-dd")))}");
            C(studio.Count > 0 && studio.All(r => r.Studio), $"Studio: {string.Join(", ", studio.Take(3).Select(r => r.Version))}");
            C(grd.All(r => !r.Url.Contains("nsd")), "Game Ready sin paquetes Studio (nsd)");
            var upd = await NvidiaDriver.CheckAsync(cts.Token);
            L($"aviso: {(upd is null ? "al dia" : $"{upd.Latest.Version} disponible, {upd.Behind} por detras")}");
            var r0 = grd[0];
            L($"descargando {r0.Url} ({r0.Size})");
            int last = -1;
            var file = await NvidiaDriver.DownloadAsync(r0.Url, new Progress<double>(p => last = (int)(p * 100)), cts.Token);
            C(new FileInfo(file).Length > 500_000_000, $"descarga {new FileInfo(file).Length / 1048576} MB");
            var dir = await NvidiaDriver.ExtractAsync(file, cts.Token);
            var comps = NvidiaDriver.Components(dir);
            C(comps.Any(c => c.Folder == "Display.Driver" && c.Required), "componentes: " + string.Join(", ", comps.Select(c => c.Folder)));
            var keep = comps.Where(c => NvidiaDriver.InPreset(c.Folder, "rec")).Select(c => c.Folder).ToList();
            L("recomendado: " + string.Join(", ", keep));
            NvidiaDriver.Prepare(dir, keep);
            var left = Directory.GetFileSystemEntries(dir).Select(Path.GetFileName).ToList();
            L("queda: " + string.Join(", ", left));
            C(!left.Any(n => n is "NvTelemetry" or "NvApp" or "GFExperience" or "NvContainer"), "sin telemetria ni NVIDIA App");
            C(File.Exists(Path.Combine(dir, "setup.exe")) && Directory.Exists(Path.Combine(dir, "NVI2")), "setup.exe y NVI2 presentes");
            var cfg = File.ReadAllText(Path.Combine(dir, "setup.cfg"));
            C(!cfg.Contains("EulaHtmlFile") || !cfg.Contains("<file name=\"${{EulaHtmlFile}}\""), "setup.cfg sin EULA/consentimiento");
            C(!cfg.Contains("<file name=\"${{PrivacyPolicyFile}}\""), "setup.cfg sin privacidad");
            var pres = Path.Combine(dir, "NVI2", "presentations.cfg");
            if (File.Exists(pres))
            {
                var px = System.Xml.Linq.XDocument.Load(pres);
                var urls = px.Descendants().Where(e => (string?)e.Attribute("name") is "ProgressPresentationUrl" or "ProgressPresentationSelectedPackageUrl").ToList();
                C(urls.Count > 0 && urls.All(e => (string?)e.Attribute("value") == ""), $"anuncios del instalador quitados ({urls.Count})");
            }
            else L("presentations.cfg no existe");
            // setup.exe sigue arrancando? (solo lectura de version)
            var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(dir, "setup.exe"));
            L($"setup.exe {vi.FileDescription} {vi.FileVersion}");
        }
        catch (Exception ex) { L("FALLO excepcion: " + ex); ok = false; }
        finally { NvidiaDriver.CleanWork(); }
        L("limpieza: " + string.Join(", ", Directory.Exists(NvidiaDriver.WorkDir) ? Directory.GetFileSystemEntries(NvidiaDriver.WorkDir).Select(Path.GetFileName) : []));
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-hud: lista los sensores que ve LibreHardwareMonitor y mide FPS por ETW unos segundos.</summary>
    public static async Task HudAsync(string reportPath)
    {
        var sb = new StringBuilder();
        void L(string s) { sb.AppendLine(s); }
        try
        {
            using var sens = new HudSensors();
            sens.Update(); await Task.Delay(1200); sens.Update();
            L($"CPU: {sens.CpuName} carga={sens.CpuLoad:0.0} mhz={sens.CpuClock:0} temp={sens.CpuTemp:0.0}");
            L($"RAM: {sens.RamName} usada={sens.RamUsedMb:0} MB");
            L($"GPU: {sens.GpuName} carga={sens.GpuLoad:0.0} mhz={sens.GpuClock:0} temp={sens.GpuTemp:0.0} vram={sens.VramUsedMb:0} MB");
            using var fps = new FpsMonitor();
            await Task.Delay(1500);
            await Task.Delay(1500);
            var pres = fps.Presenters();
            foreach (var (pid, f) in pres.Take(6)) L($"  presentando: {FpsMonitor.ProcessName(pid)} (pid {pid}) {f} fps");
            if (pres.Count > 0)
            {
                fps.Track(pres[0].Pid);
                await Task.Delay(3000);
                var r = fps.Read();
                L($"ETW {FpsMonitor.ProcessName(pres[0].Pid)}: fps={r.Fps:0} media={r.Avg:0.0} 1%={r.Low1:0.0} 0.1%={r.Low01:0.0} ultimo={r.FrameMs:0.00} ms muestras={r.Graph.Length}");
            }
            else L("ETW: ningun programa presentando fotogramas ahora mismo");
            // Controlador completo con la ventana oculta (no se guarda nada en settings.json)
            var s = App.Shared;
            bool en = s.HudEnabled, vis = s.HudVisible; int vk = s.HudHotkeyVk, mods = s.HudHotkeyMods;
            s.HudEnabled = true; s.HudVisible = false; s.HudHotkeyVk = 0x7B; s.HudHotkeyMods = 2 | 4;   // Ctrl+Shift+F12
            int ticks = 0;
            App.HudTick += () => ticks++;
            App.ApplyHud();
            L("Tecla de prueba registrada: " + App.RegisterHudHotkey() + " (" + App.HotkeyText(s.HudHotkeyMods, s.HudHotkeyVk) + ")");
            await Task.Delay(4500);
            var d = App.HudLast;
            L($"Controlador: ticks={ticks} running={App.HudRunning} proceso={d?.Process} fps={d?.Fps:0} cpu={d?.CpuLoad:0.0}% gpu={d?.GpuLoad:0.0}% {d?.GpuTemp:0}°C vram={d?.VramUsedMb:0}/{d?.VramTotalMb:0} ram={d?.RamUsedMb:0}/{d?.RamTotalMb:0}");
            s.HudEnabled = false; App.ApplyHud();
            L("Parado: running=" + App.HudRunning);
            s.HudEnabled = en; s.HudVisible = vis; s.HudHotkeyVk = vk; s.HudHotkeyMods = mods;
            L("RESULTADO: FIN");
        }
        catch (Exception ex) { L("[FAIL] Excepcion: " + ex); }
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-sensors: comprueba durante 25 s que el HUD ensena la lectura actual de la GPU y no una antigua (solo lee).</summary>
    public static async Task SensorsAsync(string reportPath)
    {
        var sb = new StringBuilder();
        try
        {
            using var sens = new HudSensors();
            int stale = 0;
            for (int i = 0; i < 25; i++)
            {
                await Task.Run(sens.Update);
                var raw = sens.RawGpus();
                var now = raw.FirstOrDefault(g => g.Name == sens.GpuName);
                bool same = now.Load == sens.GpuLoad && now.Temp == sens.GpuTemp;
                if (!same) stale++;
                sb.AppendLine($"{(same ? "OK   " : "VIEJO")} HUD: gpu={sens.GpuLoad:0}% {sens.GpuTemp:0.0}C | real: {string.Join("; ", raw.Select(g => $"{g.Name} {g.Load:0}% {g.Temp:0.0}C vram={g.Vram:0}"))} | cpu={sens.CpuLoad:0.0}%");
                await Task.Delay(1000);
            }
            sb.AppendLine(stale == 0 ? "RESULTADO: TODO OK" : $"RESULTADO: HAY FALLOS ({stale}/25 lecturas antiguas)");
        }
        catch (Exception ex) { sb.AppendLine("[FAIL] Excepcion: " + ex); }
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>Componente simulado para LibreHardwareMonitor.</summary>
    public class FakeHw : System.Reflection.DispatchProxy
    {
        public Dictionary<string, object?> Get = [];
        public Action? OnUpdate;
        protected override object? Invoke(System.Reflection.MethodInfo? m, object?[]? a)
        {
            if (m!.Name == "Update") { OnUpdate?.Invoke(); return null; }
            return Get.GetValueOrDefault(m.Name);
        }
        public static (T Item, FakeHw Fake) New<T>(params (string, object?)[] props) where T : class
        {
            var p = Create<T, FakeHw>(); var f = (FakeHw)(object)p;
            foreach (var (k, v) in props) f.Get["get_" + k] = v;
            return (p, f);
        }
    }

    /// <summary>--selftest-twogpu: PC simulado con Ryzen 7 (grafica integrada) y una Radeon dedicada, con los nombres de sensores de AMD.</summary>
    public static async Task TwoGpuAsync(string reportPath)
    {
        var sb = new StringBuilder(); bool ok = true;
        void C(bool c, string w) { sb.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
        try
        {
            static (LibreHardwareMonitor.Hardware.IHardware, FakeHw, Action<float?[]>) Hw(LibreHardwareMonitor.Hardware.HardwareType t, string name, params (LibreHardwareMonitor.Hardware.SensorType T, string N)[] sensors)
            {
                var ss = sensors.Select(x => FakeHw.New<LibreHardwareMonitor.Hardware.ISensor>(("SensorType", x.T), ("Name", x.N))).ToArray();
                var (h, f) = FakeHw.New<LibreHardwareMonitor.Hardware.IHardware>(("HardwareType", t), ("Name", name), ("Sensors", ss.Select(x => x.Item).ToArray()), ("SubHardware", Array.Empty<LibreHardwareMonitor.Hardware.IHardware>()));
                return (h, f, v => { for (int i = 0; i < v.Length; i++) ss[i].Fake.Get["get_Value"] = v[i]; });
            }
            var L = LibreHardwareMonitor.Hardware.SensorType.Load; var T = LibreHardwareMonitor.Hardware.SensorType.Temperature;
            var K = LibreHardwareMonitor.Hardware.SensorType.Clock; var M = LibreHardwareMonitor.Hardware.SensorType.SmallData;
            (LibreHardwareMonitor.Hardware.SensorType, string)[] amd = [(L, "GPU Core"), (T, "GPU Core"), (K, "GPU Core"), (M, "GPU Memory Used"), (M, "GPU Memory Total")];
            var (cpu, cpuF, cpuV) = Hw(LibreHardwareMonitor.Hardware.HardwareType.Cpu, "AMD Ryzen 7 9800X3D", (L, "CPU Total"), (T, "Core (Tctl/Tdie)"), (K, "Core #1"));
            var (igpu, _, igpuV) = Hw(LibreHardwareMonitor.Hardware.HardwareType.GpuAmd, "AMD Radeon(TM) Graphics", amd);
            var (dgpu, dgpuF, dgpuV) = Hw(LibreHardwareMonitor.Hardware.HardwareType.GpuAmd, "AMD Radeon RX 9070 XT", amd);
            foreach (var order in new[] { new[] { cpu, igpu, dgpu }, [cpu, dgpu, igpu] })
            {
                using var s = new HudSensors { Mock = order };
                sb.AppendLine(order[1] == igpu ? "-- integrada primero" : "-- dedicada primero");
                foreach (var (load, temp, iload, c) in new[] { (3f, 40f, 12f, 8f), (55f, 58f, 2f, 35f), (99f, 71f, 1f, 60f), (82f, 68f, 2f, 44f), (40f, 60f, 1f, 21f), (97f, 70f, 1f, 52f) })
                {
                    cpuV([c, 50 + c / 4, 5200]); dgpuV([load, temp, 2400 + load, 6000, 16384]); igpuV([iload, 45, 600, 300, 512]);
                    s.Update();
                    C(s.GpuName == "Radeon RX 9070 XT" && s.GpuLoad == load && s.GpuTemp == temp && s.CpuLoad == c,
                      $"real: {load}% {temp}C cpu {c}% | HUD: {s.GpuName} {s.GpuLoad}% {s.GpuTemp}C cpu {s.CpuLoad}%");
                }
                // La CPU falla: la GPU sigue y la CPU no ensena un dato antiguo
                cpuF.OnUpdate = () => throw new InvalidOperationException("prueba");
                dgpuV([66, 61, 2500, 6000, 16384]); s.Update();
                C(s.CpuLoad is null && s.CpuTemp is null && s.GpuLoad == 66, "falla la CPU: sale sin dato y la GPU sigue");
                cpuF.OnUpdate = null; s.Update();
                C(s.CpuLoad is not null, "la CPU vuelve sola");
                // El driver de la GPU no contesta: se detecta y se sabe cual es
                using (var gate = new ManualResetEventSlim())
                {
                    dgpuF.OnUpdate = () => gate.Wait();
                    var t = Task.Run(s.Update);
                    await Task.Delay(6500);
                    C(s.AgeMs > 6000 && s.Reading == "AMD Radeon RX 9070 XT", $"driver bloqueado: {s.AgeMs} ms sin respuesta de {s.Reading}");
                    gate.Set(); await t; dgpuF.OnUpdate = null;
                    C(s.AgeMs < 1000, "vuelve a responder");
                }
            }
        }
        catch (Exception ex) { C(false, "Excepcion: " + ex); }
        sb.AppendLine(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>--selftest-cs2server: arranca el servidor de verdad (si esta descargado), cambia ajustes en caliente y lo para.</summary>
    public static async Task Cs2ServerAsync(string reportPath)
    {
        var sb = new StringBuilder(); bool ok = true;
        void C(bool c, string w) { sb.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8); }
        var c = Cs2ServerConfig.Load();
        var ct = CancellationToken.None;
        try
        {
            const string gi = "\t\t\tGame_LowViolence\tcsgo_lv\r\n\r\n\t\t\tGame\tcsgo\r\n\t\t\tGame\tcore\r\n";
            var g1 = Cs2Server.GameInfo(gi, true, true);
            C(g1.Contains("Game\tcsgo/addons/metamod\r\n\t\t\tGame\tcsgo\r\n") && Cs2Server.GameInfo(g1, true, true) == g1 && Cs2Server.GameInfo(g1, false, false) == gi, "gameinfo: se pone una vez y se quita dejandolo igual");
            C(Cs2Server.WorkshopId("https://steamcommunity.com/sharedfiles/filedetails/?id=3070212801&searchtext=") == "3070212801" && Cs2Server.WorkshopId("hola") is null && !Cs2Server.ValidMap("de_dust2; quit"), "mapas: enlace del Workshop y nombres raros");
            var evil = new Cs2ServerConfig { Name = "a\"; quit; \"", Password = "x y;quit", Weapon = "ak47; quit" }; evil.Fix();
            C(!Cs2Server.Cfg(evil, true).Contains("quit;") && evil.Password == "xyquit" && evil.Weapon == "", "los textos del usuario no meten comandos");

            var st = Cs2Server.Read(c);
            sb.AppendLine($"     carpeta {c.Folder}: descargado={st.Installed} build={st.BuildId} mods={st.BotsVersion} libre={st.FreeBytes >> 30} GB, mapas={Cs2Server.Maps(c).Count}");
            if (!st.Installed) { C(false, "el servidor no esta descargado"); return; }
            if (st.Running) { C(false, "el servidor ya estaba en marcha: no se toca"); return; }
            await Cs2Server.InstallModsAsync(c, null, ct);
            C(Cs2Server.Read(c).BotsVersion is not null, "mods descargados y verificados: " + Cs2Server.Read(c).BotsVersion);

            async Task<string> Q(string cmd) => (await Cs2Server.RconAsync(c, ct, cmd)).Trim();
            async Task Case(string what, Cs2ServerConfig x, bool mods, Func<Task> check)
            {
                var sw = Stopwatch.StartNew();
                try { await Cs2Server.StartAsync(x, mods, ct); C(true, $"{what}: arranca en {sw.Elapsed.TotalSeconds:0} s"); await Task.Delay(9000); await check(); }
                catch (Exception ex) { C(false, what + ": " + ex.Message); }
                finally { await Cs2Server.StopAsync(x); C(!Cs2Server.Running(x), what + ": se para"); await Task.Delay(1500); }
            }

            var a = Cs2ServerConfig.Load(); a.Mode = "dm"; a.Map = "de_dust2"; a.SmartBots = true; a.Sounds = true; a.PlayerLook = false; a.Level = "High"; a.Aim = "head"; a.Nades = "less"; a.Weapon = "ak47"; a.Bots = 10; a.Lan = false; a.Password = "";
            await Case("bots mejorados", a, true, async () =>
            {
                var i = await Cs2Server.InfoAsync(a, ct);
                C(i is { Map: "de_dust2" } && i.Players + i.Bots == 10, $"mapa y bots: {i}");
                var pl = await Q("css_plugins list"); var loaded = new[] { "Bot AI", "BotAimImprover", "Smarter-Bot", "NadeSystem", "QuakeSounds", "RefillOnKill" };
                C(loaded.All(pl.Contains) && !pl.Contains("BotHider") && !pl.Contains("Randomizer"), "plugins: " + pl.Replace("\n", " | "));
                C((await Q("bot_aim")).Contains("HEAD") && (await Q("bot_nades")).Contains("less"), "punteria y granadas desde el .cfg");
                C((await Q("mp_respawn_on_death_ct")).Contains("true") || (await Q("mp_respawn_on_death_ct")).Contains("1"), "reglas de deathmatch");
                C(!SystemInfo.IsRunning("cs2") || Process.GetProcessesByName("cs2").Length > 1, "RNX no confunde el servidor con el juego");
                a.Bots = 6; a.Aim = "body"; a.Name = "Prueba en caliente"; a.HealthPerKill = 25;
                await Cs2Server.ApplyAsync(a, true, ct); await Task.Delay(6000);
                i = await Cs2Server.InfoAsync(a, ct);
                string aim = await Q("bot_aim"), hn = await Q("hostname");
                C(aim.Contains("BODY") && hn.Contains("Prueba en caliente"), $"cambios sin reiniciar: {aim} / {hn}");
                C(i is not null && i.Players + i.Bots == 6, $"menos bots sin reiniciar: {i}");
                a.Bots = 8; await Cs2Server.ApplyAsync(a, true, ct); await Task.Delay(4000); i = await Cs2Server.InfoAsync(a, ct);
                C(i is not null && i.Players + i.Bots == 8, $"mas bots sin reiniciar: {i}");
                a.Bots = 6; await Cs2Server.ApplyAsync(a, true, ct);
                C((await Q("css_plugins list")).Contains("RefillOnKill"), "vida por baja recargada en caliente");
                a.Map = "de_mirage"; await Cs2Server.ChangeMapAsync(a, ct); await Task.Delay(20000);
                i = await Cs2Server.InfoAsync(a, ct);
                C(i is { Map: "de_mirage" } && i.Players + i.Bots == 6, $"cambio de mapa: {i}");
                // No hiberna: los bots juegan entre ellos: estabilidad y consumo reales
                await Q("bot_quota 12");
                TimeSpan Cpu() => Process.GetProcessesByName("cs2").Where(Cs2Server.IsServerProcess).Select(p => p.TotalProcessorTime).DefaultIfEmpty().Max();
                var c0 = Cpu(); await Task.Delay(90000); var used = (Cpu() - c0).TotalSeconds / 90 * 100;
                C(Cs2Server.Running(a), $"sigue en pie tras 90 s de partida entre 12 bots; CPU {used:0} % de un nucleo");
            });
            var b = Cs2ServerConfig.Load(); b.Mode = "comp"; b.Map = "de_inferno"; b.SmartBots = false; b.Sounds = false; b.ValveLevel = 3; b.Bots = 9; b.Lan = false; b.Password = "";
            await Case("bots de Valve, competitivo", b, true, async () =>
            {
                var i = await Cs2Server.InfoAsync(b, ct); var pl = await Q("css_plugins list");
                C(i is { Map: "de_inferno", Bots: 9 }, $"mapa y bots: {i}");
                C(pl.Contains("RefillOnKill") && !pl.Contains("Smarter") && !pl.Contains("Quake"), "solo RefillOnKill");
                C((await Q("bot_difficulty")).Contains('3') && (await Q("sv_cheats")).Contains("false"), "dificultad 3 y sin trucos");
            });
            await Case("sin mods", b, false, async () => C((await Q("meta list")).Contains("Unknown command"), "Metamod no carga"));
        }
        catch (Exception ex) { C(false, "Excepcion: " + ex); }
        finally
        {
            sb.AppendLine(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
            await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
        }
    }

    /// <summary>--selftest-empty: arbol de prueba (borrar y volver a crear) y una busqueda real de solo lectura en todos los discos.</summary>
    public static async Task EmptyAsync(string reportPath)
    {
        var sb = new StringBuilder(); bool ok = true;
        void C(bool c, string w) { sb.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
        var root = Path.Combine(Path.GetTempPath(), "rnx_empty_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            EmptyItems.UndoOverride = root + "_undo.json";
            string P(string p) => Path.Combine(root, p);
            void D(string p) => Directory.CreateDirectory(P(p));
            void F(string p, string t = "") { Directory.CreateDirectory(Path.GetDirectoryName(P(p))!); File.WriteAllText(P(p), t); }
            D(@"a\vacia\dentro\mas"); D(@"a\otra"); F(@"a\lleno\x.txt", "hola"); F(@"a\cero.txt"); F(@"a\lectura.txt"); File.SetAttributes(P(@"a\lectura.txt"), FileAttributes.ReadOnly);
            F(@"proyecto\.git\HEAD", "x"); F(@"proyecto\src\__init__.py"); D(@"proyecto\build");
            F(@"juego\juego.exe", "x"); D(@"juego\logs");
            D(@"Windows\vacia"); D(@"$Recycle.Bin\x");
            F(@"a\sistema.dat"); File.SetAttributes(P(@"a\sistema.dat"), FileAttributes.System);
            var tgt = root + "_destino"; Directory.CreateDirectory(tgt);
            bool link = false; try { Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{P(@"a\union")}\" \"{tgt}\"") { CreateNoWindow = true })!.WaitForExit(); link = Directory.Exists(P(@"a\union")); } catch { }

            var found = EmptyItems.Find([root], null, CancellationToken.None);
            string Rel(EmptyItems.Item i) => Path.GetRelativePath(root, i.Path) + (i.Caution ? "!" : "");
            var got = found.Select(Rel).ToHashSet();
            string[] want = [@"a\vacia", @"a\otra", @"a\cero.txt", @"a\lectura.txt", @"proyecto\src\__init__.py!", @"proyecto\build!", @"juego\logs!"];
            C(got.SetEquals(want), "encuentra justo lo vacio (programas y proyectos con aviso): " + string.Join(", ", got.Order()) + (got.SetEquals(want) ? "" : "  ESPERADO " + string.Join(", ", want)));
            C(!got.Any(g => g.Contains("union")) && link, "no entra en enlaces ni los propone");
            C(found.Where(i => i.Caution).All(i => !i.Selected) && found.Where(i => !i.Caution).All(i => i.Selected), "marcados solo los propios");

            File.WriteAllText(P(@"a\cero.txt"), "ahora tiene contenido"); File.WriteAllText(P(@"a\vacia\dentro\nuevo.txt"), "importante");
            var r = EmptyItems.Delete(found.Where(i => i.Selected).ToList(), null, CancellationToken.None);
            C(File.ReadAllText(P(@"a\cero.txt")).Length > 0 && File.Exists(P(@"a\vacia\dentro\nuevo.txt")) && r.Skipped == 2, "lo que ya no esta vacio se conserva");
            C(!Directory.Exists(P(@"a\otra")) && !File.Exists(P(@"a\lectura.txt")) && r is { Dirs: 1, Files: 1, Failed: 0 }, $"borra el resto ({r})");
            C(Directory.Exists(P(@"proyecto\build")) && File.Exists(P(@"a\sistema.dat")) && Directory.Exists(tgt), "no toca proyectos sin marcar, archivos de sistema ni el destino del enlace");
            File.Delete(P(@"a\vacia\dentro\nuevo.txt"));
            EmptyItems.Delete(found.Where(i => i.Path.EndsWith("vacia")).ToList(), null, CancellationToken.None);
            C(!Directory.Exists(P(@"a\vacia")), "borra carpetas vacias anidadas");
            var u = EmptyItems.Undo(); C(Directory.Exists(P(@"a\vacia\dentro\mas")) && u.Failed == 0, "vuelve a crear las anidadas");
            u = EmptyItems.Undo(); C(Directory.Exists(P(@"a\otra")) && new FileInfo(P(@"a\lectura.txt")) is { Exists: true, IsReadOnly: true, Length: 0 } && EmptyItems.UndoCount == 0, "y las del borrado anterior, con sus atributos");

            var sw = Stopwatch.StartNew();
            var real = await Task.Run(() => EmptyItems.Find(EmptyItems.Drives(), null, CancellationToken.None));
            sb.AppendLine($"     busqueda real (solo lectura) en {string.Join(" ", EmptyItems.Drives())}: {sw.Elapsed.TotalSeconds:0} s, carpetas {real.Count(i => i.IsDir)}, archivos {real.Count(i => !i.IsDir)}, con aviso {real.Count(i => i.Caution)}");
            C(!real.Any(i => i.Path.StartsWith(Sys.WinDir + @"\", StringComparison.OrdinalIgnoreCase)), "nada de Windows");
            foreach (var g in real.Where(i => !i.Caution).GroupBy(i => string.Join('\\', i.Path.Split('\\').Take(4))).OrderByDescending(g => g.Count()).Take(45)) sb.AppendLine($"     {g.Count(),6}  {g.Key}");
        }
        catch (Exception ex) { C(false, "Excepcion: " + ex); }
        finally
        {
            EmptyItems.UndoOverride = null;
            try { foreach (var f in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })) File.SetAttributes(f, FileAttributes.Normal); } catch { }
            try { Directory.Delete(Path.Combine(root, "a", "union")); } catch { }
            foreach (var p in new[] { root, root + "_destino" }) try { Directory.Delete(p, true); } catch { }
            try { File.Delete(root + "_undo.json"); } catch { }
        }
        sb.AppendLine(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }

    private static string Netsh(string args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"), args)
        { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return o;
    }

    /// <summary>Mapa del disco y duplicados sobre una carpeta temporal propia (se borra al terminar).</summary>
    public static async Task DisksAsync(string reportPath)
    {
        var sb = new StringBuilder(); bool ok = true;
        void L(string s) => sb.AppendLine(s);
        void C(bool cond, string what) { L((cond ? "[OK]   " : "[FAIL] ") + what); ok &= cond; }
        var root = Path.Combine(Path.GetTempPath(), "rnx_disks_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await Task.Run(() =>
            {
                var rnd = new Random(3);
                byte[] Bytes(int n) { var b = new byte[n]; rnd.NextBytes(b); return b; }
                Directory.CreateDirectory(Path.Combine(root, "a", "b"));
                Directory.CreateDirectory(Path.Combine(root, "c"));
                var big = Bytes(300_000); var small = Bytes(2_000_000);
                File.WriteAllBytes(Path.Combine(root, "a", "uno.bin"), big);
                File.WriteAllBytes(Path.Combine(root, "a", "b", "uno (1).bin"), big);
                File.WriteAllBytes(Path.Combine(root, "c", "uno copia.bin"), big);
                // Mismo tamano y mismo comienzo, distinto final: no son duplicados
                var other = (byte[])big.Clone(); other[^1] ^= 0xFF;
                File.WriteAllBytes(Path.Combine(root, "c", "parecido.bin"), other);
                File.WriteAllBytes(Path.Combine(root, "c", "dos.bin"), small);
                File.WriteAllBytes(Path.Combine(root, "dos-otra.bin"), small);
                File.WriteAllBytes(Path.Combine(root, "pequeno.bin"), Bytes(10));
                File.WriteAllBytes(Path.Combine(root, "c", "pequeno2.bin"), File.ReadAllBytes(Path.Combine(root, "pequeno.bin")));
            });
            var sw = Stopwatch.StartNew();
            var g = await Task.Run(() => Duplicates.Find([root], 1024, null, CancellationToken.None));
            L($"duplicados en {sw.ElapsedMilliseconds} ms: " + string.Join(" | ", g.Select(x => x.Files.Count + "x" + x.Size)));
            C(g.Count == 2, "dos grupos (los de 10 bytes no cuentan por el minimo)");
            C(g.Count == 2 && g[0].Size == 2_000_000 && g[0].Files.Count == 2, "primero el que mas espacio desperdicia");
            C(g.Count == 2 && g[1].Files.Count == 3 && !g[1].Files.Any(f => f.Path.EndsWith("parecido.bin")), "el parecido no es duplicado");
            var g2 = await Task.Run(() => Duplicates.Find([root, Path.Combine(root, "c")], 1, null, CancellationToken.None));
            C(g2.Count == 3 && g2.Sum(x => x.Files.Count) == 7, "carpetas que se solapan no cuentan dos veces el mismo archivo");

            var n = await Task.Run(() => DiskMap.Scan(root, null, CancellationToken.None));
            long real = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            C(n.Size == real, $"mapa: {n.Size} bytes = {real}");
            C(n.Children[0].Name == "c" && n.Children[0].Children.Count == 0 && n.FileCount == 2, "carpetas de mayor a menor y archivos sueltos aparte");
            var a = n.Children.First(x => x.Name == "a");
            C(a.Children.Single().Parent == a && a.FilesSize == 300_000, "padres y archivos propios");

            double[] v = [500, 300, 120, 50, 20, 10];
            var t = DiskMap.Squarify(v, 0, 0, 400, 200);
            double area = t.Sum(x => x.W * x.H);
            C(t.Count == 6 && Math.Abs(area - 80000) < 0.5, $"bloques: {t.Count}, area {area:0}");
            C(t.All(x => x.X >= -0.01 && x.Y >= -0.01 && x.X + x.W <= 400.01 && x.Y + x.H <= 200.01), "dentro del rectangulo");
            C(t.All(x => Math.Abs(x.W * x.H - v[x.Index] / 1000 * 80000) < 0.5), "cada bloque en proporcion a su tamano");
            bool overlap = false;
            for (int i = 0; i < t.Count; i++) for (int j = i + 1; j < t.Count; j++)
                if (Math.Min(t[i].X + t[i].W, t[j].X + t[j].W) - Math.Max(t[i].X, t[j].X) > 0.01 && Math.Min(t[i].Y + t[i].H, t[j].Y + t[j].H) - Math.Max(t[i].Y, t[j].Y) > 0.01) overlap = true;
            C(!overlap, "sin solaparse");
            C(DiskMap.Squarify([], 0, 0, 10, 10).Count == 0 && DiskMap.Squarify([0, 0], 0, 0, 10, 10).Count == 0, "vacio sin errores");
            L("unidades: " + string.Join(", ", DiskMap.Drives().Select(d => d.Label)));

            // Restos de NVIDIA: salida de pnputil en espanol con tres versiones del driver y otra grafica
            {
                const string pn = "Utilidad PnP de Microsoft\r\n\r\nNombre publicado:     oem19.inf\r\nNombre original:      nv_dispi.inf\r\nNombre del proveedor: NVIDIA\r\nVersion del controlador: 11/28/2026 32.0.16.2147\r\n\r\n"
                                + "Nombre publicado:     oem7.inf\r\nNombre original:      nv_dispi.inf\r\nNombre del proveedor: NVIDIA\r\nVersion del controlador: 05/10/2026 32.0.15.9186\r\n\r\n"
                                + "Nombre publicado:     oem3.inf\r\nNombre original:      iigd_dch.inf\r\nNombre del proveedor: Intel\r\nVersion del controlador: 01/01/2026 31.0.101.5000\r\n\r\n"
                                + "Nombre publicado:     oem12.inf\r\nNombre original:      nv_dispi.inf\r\nNombre del proveedor: NVIDIA\r\nVersion del controlador: 09/01/2026 32.0.15.9600\r\n";
                var pk = NvidiaLeftovers.Parse(pn);
                var old = NvidiaLeftovers.Old(pk);
                C(pk.Count == 3 && old.Count == 2 && old.All(p => p.Inf != "oem19.inf") && !old.Any(p => p.Inf == "oem3.inf"),
                  "restos NVIDIA: se quitan las 2 versiones antiguas, se deja la nueva y no se toca Intel (" + string.Join(" ", old.Select(p => p.Inf)) + ")");
            }

            // Administracion 5.8.0: lo que contesta el servidor, la prueba para migrar y la version minima (sin red)
            {
                var j = System.Text.Json.JsonDocument.Parse("""{"ok":true,"active":true,"admin":true,"can_admin":true,"beta":true,"no_p2p":false,"offline_days":14,"min_version":"5.7.0","notice":{"id":7,"text":"hola","level":"important"}}""").RootElement;
                var st = Online.Parse(j);
                C(st.Active && st.Admin && st.CanAdmin && st.Beta && !st.NoP2P && st.OfflineDays == 14 && st.MinVersion == "5.7.0" && st.Notice is { Id: 7, Text: "hola", Important: true },
                  "admin: la respuesta del servidor se lee entera (activo, admin, beta, dias, version minima y aviso)");
                var off = Online.Parse(System.Text.Json.JsonDocument.Parse("""{"ok":true,"active":false,"reason":"admin","notice":null}""").RootElement);
                C(!off.Active && off.Reason == "admin" && off.Notice is null && off.OfflineDays == 30, "admin: dado de baja se lee como baja, sin aviso y con 30 dias por defecto");
                C(!Online.BelowMinimum(st) && Online.BelowMinimum(st with { MinVersion = "99.0.0" }) && !Online.BelowMinimum(st with { MinVersion = "" }),
                  "admin: version minima (5.7.0 no obliga, 99.0.0 obliga, vacia no obliga)");
                var prev = Online.Last;
                Online.SetForTest(st);
                C(Online.Beta(new Settings()), "admin: el canal beta que pone el admin cuenta aunque el usuario no lo haya elegido");
                Online.SetForTest(prev);
                var mh = Activation.MachineHash();
                C(mh.Length == 64 && mh.All(Uri.IsHexDigit) && mh == mh.ToLowerInvariant(), "admin: huella del equipo en hexadecimal (no se envia el MachineGuid)");
                if (Activation.IsActivated())
                {
                    var p = Activation.MigrationProof("token-de-prueba");
                    C(p is { Length: 64 } && p.All(Uri.IsHexDigit) && p != Activation.MigrationProof("otro-token"), "admin: prueba de migracion distinta por usuario y en hexadecimal");
                    var sig = Activation.Sign("123");
                    C(sig is { Length: > 20 } && sig == Activation.Sign("123") && sig != Activation.Sign("124"), "admin: firma local de la ultima comprobacion");
                }
                C(MainWindow.AuditText("active:off", "mario") == Loc.T("adm.a.active.off", "mario") && MainWindow.AuditText("raro", "x") == "raro x", "admin: historial legible y acciones desconocidas tal cual");
            }

            // Admin: el desplegable de version minima tiene ninguna y todas desde la 5.8.0, la mas nueva primero
            {
                var mv = MainWindow.MinVersionChoices([new(5, 8, 3), new(5, 7, 10), new(5, 8, 0), new(5, 8, 1)], new Version(5, 8, 6), "");
                C(string.Join(",", mv) == ",5.8.6,5.8.3,5.8.1,5.8.0", "admin: versiones del desplegable: " + string.Join(",", mv));
                C(MainWindow.MinVersionChoices(Changelog.KnownVersions(), new Version(5, 8, 6), "").Count >= 7, "admin: el desplegable conoce las versiones publicadas");
                // Windows 26H2: preparar y deshacer sobre una clave de PRUEBA (HKCU\Software\RNX_selftest_winup), nunca HKLM
                {
                    const string testRoot = @"Software\RNX_selftest_winup";
                    Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(testRoot, false);
                    using var wr = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(testRoot);
                    var saved = Path.Combine(Path.GetTempPath(), "rnx_winup_test.json");
                    if (File.Exists(saved)) File.Delete(saved);
                    using (var p = wr.CreateSubKey(WinUpgrade.PolicyPath))
                    { p.SetValue("TargetReleaseVersion", 1, Microsoft.Win32.RegistryValueKind.DWord); p.SetValue("TargetReleaseVersionInfo", "23H2"); p.SetValue("ProductVersion", "Windows 11"); p.SetValue("ExcludeWUDriversInQualityUpdate", 1, Microsoft.Win32.RegistryValueKind.DWord); }
                    using (var p = wr.OpenSubKey(WinUpgrade.PolicyPath)) C(WinUpgrade.PinnedVersion(p) == "23H2", "26H2: detecta Windows Update fijado en 23H2");
                    WinUpgrade.Prepare(wr, saved, allowUnsupported: true);
                    using (var p = wr.OpenSubKey(WinUpgrade.PolicyPath)) C(WinUpgrade.PinnedVersion(p) == "26H2", "26H2: preparar lo fija en 26H2");
                    using (var m = wr.OpenSubKey(WinUpgrade.MoSetupPath)) C(m?.GetValue(WinUpgrade.BypassValue) is int b && b == 1, "26H2: permite procesador/TPM no compatibles si se pide");
                    WinUpgrade.Prepare(wr, saved, allowUnsupported: false);   // preparar dos veces no pierde lo de antes
                    WinUpgrade.Undo(wr, saved, upgraded: false);
                    using (var p = wr.OpenSubKey(WinUpgrade.PolicyPath)) C(WinUpgrade.PinnedVersion(p) == "23H2" && p!.GetValue("ExcludeWUDriversInQualityUpdate") is int ex && ex == 1, "26H2: deshacer deja la politica como estaba (y no toca lo demas)");
                    using (var m = wr.OpenSubKey(WinUpgrade.MoSetupPath)) C(m?.GetValue(WinUpgrade.BypassValue) is null, "26H2: deshacer quita lo de procesador no compatible");
                    WinUpgrade.Prepare(wr, saved, allowUnsupported: false);
                    WinUpgrade.Undo(wr, saved, upgraded: true);
                    using (var p = wr.OpenSubKey(WinUpgrade.PolicyPath)) C(WinUpgrade.PinnedVersion(p) is null && p!.GetValue("TargetReleaseVersionInfo") is null && p.GetValue("ExcludeWUDriversInQualityUpdate") is int ex2 && ex2 == 1, "26H2: ya actualizado, quita la fijacion (no vuelve a la 23H2)");
                    C(!File.Exists(saved), "26H2: no deja nada guardado al terminar");
                    Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(testRoot, false);
                    C(WinUpgrade.Needs(22631, "23H2") && WinUpgrade.Needs(26100, "24H2") && WinUpgrade.Needs(26200, "25H2") && WinUpgrade.Needs(19045, "22H2")
                      && !WinUpgrade.Needs(26300, "26H2") && !WinUpgrade.Needs(26400, "27H1") && WinUpgrade.Needs(26200, "") && !WinUpgrade.Needs(26300, ""), "26H2: bolita para 23H2, 24H2, 25H2 y Windows 10; no para 26H2 o mas nueva");
                    C(WinUpgrade.CurrentBuild() > 0, $"26H2: compilacion de este PC {WinUpgrade.CurrentBuild()} (necesita: {WinUpgrade.NeedsUpgrade()})");
                }
                // Avisos "hasta la version": todas, la proxima (5.8.7) y las publicadas desde la 5.8.1
                var nu = MainWindow.NoticeUntilChoices([new(5, 8, 3), new(5, 8, 0), new(5, 7, 9)], new Version(5, 8, 6));
                C(string.Join(",", nu) == ",5.8.7,5.8.6,5.8.3", "admin: hasta version: " + string.Join(",", nu));
            }

            // Novedades al saltar varias versiones: de la instalada (sin ella) a la nueva (con ella), la mas nueva primero
            {
                var es = new List<Changelog.Entry> { new(new Version(5, 8, 5), "a", ["x"]), new(new Version(5, 8, 4), "b", ["y"]), new(new Version(5, 8, 1), "c", ["z"]),
                                                     new(new Version(5, 8, 0), "d", ["w"]), new(new Version(5, 9, 0), "e", ["v"]), new(new Version(5, 8, 3), "f", []) };
                var sk = MainWindow.SkippedVersions(es, new Version(5, 8, 0), new Version(5, 8, 5));
                C(string.Join(",", sk.Select(x => x.Item1.ToString(3))) == "5.8.5,5.8.4,5.8.1", "novedades de todas las versiones saltadas: " + string.Join(",", sk.Select(x => x.Item1.ToString(3))));
                C(MainWindow.SkippedVersions(es, new Version(5, 8, 4), new Version(5, 8, 5)).Count == 1, "novedades de una sola version si solo se salta una");
            }

            // Descargas (Prism): respuesta del ayudante, huella SHA256 y navegadores (sin abrir Prism ni descargar nada)
            {
                var j = System.Text.Json.JsonDocument.Parse("""{"total":2,"downloads":[{"id":"a1","fileName":"blender.msi","url":"https://download.blender.org/x.msi","kind":"http","status":"downloading","percent":63.2,"downloaded":242221056,"size":383778816,"speed":12687769.6,"etaSeconds":11,"detail":null,"folder":"C:\\D","path":"C:\\D\\blender.msi","error":null,"addedAt":1766900000000,"finishedAt":null,"inTrash":false},{"id":"b2","fileName":"","url":"magnet:?xt=urn:btih:x","kind":"torrent","status":"failed","percent":null,"downloaded":0,"size":null,"speed":null,"etaSeconds":null,"error":"404","addedAt":1766900000000}]}""").RootElement;
                var l = PrismDm.ParseList(j);
                C(l.Count == 2 && l[0] is { Id: "a1", Name: "blender.msi", Status: "downloading", Percent: 63.2, Size: 383778816, Eta: 11 } && l[0].Added?.Year >= 2025
                  && l[1] is { Name: "magnet:?xt=urn:btih:x", Size: null, Percent: null, Error: "404" } && PrismDm.Active(l[0].Status) && PrismDm.Failed(l[1].Status),
                  "descargas: la lista de Prism se lee entera (nombre, estado, progreso, tamano, tiempo, error)");
                C(PrismDm.ParseList(default).Count == 0 && PrismDm.TotalBytes(System.Text.Json.JsonDocument.Parse("""{"statistics":{"total":{"bytes":123}}}""").RootElement) == 123,
                  "descargas: respuesta vacia o incompleta no falla y las estadisticas se leen");
                const string sums = "7208ae01c81daf23f399f0fad56677fb0213807ce9ba9336c087315bf1fbdfc3  Prism_1.4.4_x64-setup.exe\naaaa  otro.zip\n";
                C(PrismDm.SumFor(sums, "Prism_1.4.4_x64-setup.exe") == "7208ae01c81daf23f399f0fad56677fb0213807ce9ba9336c087315bf1fbdfc3" && PrismDm.SumFor(sums, "otro.zip") is null && PrismDm.SumFor(sums, "nada.exe") is null,
                  "descargas: huella SHA256 de SHA256SUMS.txt (y nada si falta o no es valida)");
                C(PrismDm.Newer("1.4.5", "1.4.4") && !PrismDm.Newer("1.4.4", "1.4.4") && !PrismDm.Newer(null, "1.4.4"), "descargas: aviso de version nueva de Prism");
                var br = PrismDm.Browsers();
                C(br.All(b => b.Name.Length > 0), "descargas: navegadores detectados: " + (br.Count == 0 ? "ninguno" : string.Join(", ", br.Select(b => b.Name + (b.HasPrism ? " (Prism)" : "") + (b.HasIdm ? " (IDM)" : "")))));
                C(MainWindow.DlSize(1536) == "2 KB" && MainWindow.DlSize(5L << 30) == "5,0 GB" || MainWindow.DlSize(5L << 30) == "5.0 GB", "descargas: tamanos legibles");
            }

            // Sensores de respaldo (los que usa el HUD en ARM o si la libreria falla)
            using (var hs = new HudSensors())
            {
                var (cpu, ram, tot) = hs.TestFallback();
                C(cpu is >= 0 and <= 100 && ram > 0 && tot > ram && tot > 1024, $"HUD sin libreria: CPU {cpu:0.0} %, RAM {ram:0} de {tot:0} MB");
                C(!SystemInfo.IsArm64 && SystemInfo.CpuName() != "CPU", "arquitectura x64 detectada y nombre de CPU: " + SystemInfo.CpuName());
            }

            // CS2 pantalla completa: marca sobre un exe inventado, respetando otras marcas que ya tuviera
            const string fakeExe = @"C:\RNX_selftest\cs2.exe";
            const string layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(layers)) k.SetValue(fakeExe, "~ RUNASADMIN");
                GameCheck.SetFsoDisabled(fakeExe, true);
                string? Val() { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(layers); return k?.GetValue(fakeExe) as string; }
                C(Val() == "~ RUNASADMIN DISABLEDXMAXIMIZEDWINDOWEDMODE" && GameCheck.FsoDisabled(fakeExe), "pantalla completa: se marca sin quitar otras marcas (" + Val() + ")");
                GameCheck.SetFsoDisabled(fakeExe, true);
                C(Val() == "~ RUNASADMIN DISABLEDXMAXIMIZEDWINDOWEDMODE", "pantalla completa: marcar dos veces no la duplica");
                GameCheck.SetFsoDisabled(fakeExe, false);
                C(Val() == "~ RUNASADMIN" && !GameCheck.FsoDisabled(fakeExe), "pantalla completa: se quita y quedan las demas");
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(layers)) k.SetValue(fakeExe, "~ DISABLEDXMAXIMIZEDWINDOWEDMODE");
                GameCheck.SetFsoDisabled(fakeExe, false);
                C(Val() is null, "pantalla completa: si no queda ninguna marca se borra el valor");
            }
            finally { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(layers, true); k?.DeleteValue(fakeExe, false); }

            // Resoluciones personalizadas sobre una clave de prueba en HKCU (no se toca la del driver)
            const string tk = @"Software\RNX_selftest_res";
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(tk))
                {
                    var r1352 = new CustomRes.Res(1352, 1080);
                    CustomRes.WriteNvidia(k, CustomRes.ReadNvidia(k).Append(r1352));
                    var added = CustomRes.Added(k, CustomRes.Vendor.Nvidia);
                    C(added.Count == 1 && added[0] == r1352, "resoluciones: detecta solo la anadida (" + string.Join(" ", added) + ")");
                    // El driver nuevo deja la lista de fabrica
                    k.DeleteValue("NV_Modes", false);
                    var cur = CustomRes.ReadNvidia(k);
                    var missing = CustomRes.ParseKept(["1352x1080", "basura", "1x1"]).Where(r => !cur.Contains(r)).ToList();
                    CustomRes.WriteNvidia(k, cur.Concat(missing));
                    C(missing.Count == 1 && CustomRes.ReadNvidia(k).Contains(r1352) && CustomRes.ReadNvidia(k).Count == cur.Count + 1, "resoluciones: tras reinstalar el driver se crea otra vez 1352x1080");
                }
            }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(tk, false); }

            // Ajustes del backup (solo en memoria)
            var s1 = new Settings { Autostart = true, ScheduleFreq = "weekly", HudScene = "rust", HudLocked = false, VideoAccount = "123", WuDriversBlock = false,
                NewPcApps = ["7zip.7zip|7-Zip"], LanKnown = ["aa-bb"], LanNames = new() { ["aa-bb"] = "Movil" }, GcAccepted = ["mouse=on"],
                BenchRuns = [new() { Note = "x", Avg = 500, Low1 = 200, Low01 = 150 }], ShaderPath = @"X:\no" };
            var json = s1.ExportPortable();
            var s2 = new Settings(); s2.ImportPortable(json);
            C(s2.Autostart && s2.ScheduleFreq == "weekly" && s2.HudScene == "rust" && !s2.HudLocked && s2.VideoAccount == "123" && !s2.WuDriversBlock, "backup: inicio, programacion, HUD, video y bloqueo de drivers");
            C(s2.NewPcApps.Count == 1 && s2.LanNames["aa-bb"] == "Movil" && s2.LanKnown.Count == 1 && s2.GcAccepted[0] == "mouse=on" && s2.BenchRuns[0].Low1 == 200, "backup: PC nuevo, red, PC para jugar y pruebas");
            C(!json.Contains("ShaderPath") && !json.Contains("FirstRunDone") && new Settings().WuDriversBlock, "lo que depende del PC no viaja y bloquear drivers viene activado");
            L("carpetas por defecto: " + string.Join(", ", Duplicates.DefaultFolders().Select(Path.GetFileName)));
        }
        catch (Exception ex) { L("FALLO excepcion: " + ex); ok = false; }
        finally { try { Directory.Delete(root, true); } catch { } }
        L(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await File.WriteAllTextAsync(reportPath, sb.ToString(), Encoding.UTF8);
    }
}
