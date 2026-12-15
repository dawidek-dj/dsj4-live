// DSJ4 Live - starter (DSJ4-Live.exe)
// Zastepuje START.bat: przy kazdym uruchomieniu sprawdza na GitHubie, czy jest nowa wersja programu,
// sam ja instaluje, a potem uruchamia program\DSJ4-Live.ps1 w tym samym oknie.
// Za pierwszym razem pyta, kim jest gracz (gracz albo admin z haslem).
//
// Kompilacja (Linux/mono albo Windows):
//   mcs -sdk:4.5 -target:winexe -win32icon:DSJ4-Live.ico -out:DSJ4-Live.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll DSJ4-Live-starter.cs OknoGlowne.cs Nakladka.cs
//
// Napisy w konsoli bez polskich znakow (stara czcionka konsoli psuje ogonki), w okienku z ogonkami.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("Deluxe Ski Jump 4 - Live")]
[assembly: AssemblyProduct("Deluxe Ski Jump 4 - Live")]
[assembly: AssemblyDescription("Wyniki na zywo z Deluxe Ski Jump 4")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Starter
{
    const string StarterVer = "15.12.2026-2";
    const string AppName = "Deluxe Ski Jump 4 - Live";
    // Aktualizacje: publiczne repo z neutralna nazwa trzyma tylko tablice i spakowane (gzip) pliki programu,
    // manifest w u/m.gz, kazdy plik z "sha" = skrot rozpakowanego pliku. Kod zrodlowy jest w prywatnym repo.
    // Stare repo (zwykle pliki, aktualizacja/wersja.json) jest zapasowe: dziala, dopoki jest publiczne.
    const string Repo = "dawidek-dj/ds-x-j4-live";
    const string OldRepo = "dawidek-dj/dsj4-live";
    public const string BoardUrl = "https://dawidek-dj.github.io/ds-x-j4-live/";
    static string UseRepo = Repo;       // repo, z ktorego idzie ta aktualizacja
    static bool Packed = true;          // true = pliki spakowane gzipem (nowe repo)
    const string DefaultAdmin = "Dawid";
    const string DefaultPassHash = "c04cb8f7651091d8c9f64a4989e48248cec0c6a7651cc76535b9b5523b8f6f6d";
    const string PassSalt = "dsj4live|";

    static string Dir;           // folder instalacji (tam, gdzie lezy exe)
    static string ExePath;
    static string Branch = "main";
    static string InstalledExe = null;
    static OknoGlowne Gui;             // okno programu (null = tryb konsoli --konsola)
    static string[] Args;
    static bool skipUpdate, afterSelf, consoleOnly;
    static string folderArg;
    static List<string> pass;   // tryb po instalatorze: exe w Program Files (tylko do odczytu)
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    class Net : WebClient
    {
        protected override WebRequest GetWebRequest(Uri address)
        {
            var r = base.GetWebRequest(address);
            r.Timeout = 20000;
            var h = r as HttpWebRequest;
            if (h != null) { h.UserAgent = "DSJ4-Live-starter"; h.ReadWriteTimeout = 30000; }
            return r;
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        foreach (var a in args)      // instalator sprawdza haslo admina (kod wyjscia 0 = dobre), bez okna i bez internetu
            if (a.StartsWith("--sprawdz-haslo=")) return CheckPass(a.Substring(16), DefaultPassHash) ? 0 : 1;
        try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }   // TLS 1.2
        try { Console.Title = AppName; } catch { }
        ExePath = Assembly.GetExecutingAssembly().Location;
        Dir = Path.GetDirectoryName(ExePath);

        Args = args;
        skipUpdate = false; afterSelf = false; consoleOnly = false;
        bool showFolder = false, settings = false;
        folderArg = null;
        pass = new List<string>();
        foreach (var a in args)
        {
            if (a == "--bez-aktualizacji") skipUpdate = true;
            else if (a.StartsWith("--folder=")) folderArg = a.Substring(9);
            else if (a.StartsWith("--z=")) InstalledExe = a.Substring(4);
            else if (a == "--pokaz-folder") showFolder = true;
            else if (a == "--ustawienia") settings = true;
            else if (a == "--po-aktualizacji") afterSelf = true;
            else if (a == "--konsola") consoleOnly = true;
            else if (a.StartsWith("--galaz=")) Branch = a.Substring(8);
            else pass.Add(a);
        }

        // zainstalowany instalatorem: instalator daje uzytkownikom prawo zapisu do folderu instalacji,
        // wiec program, ustawienia i aktualizacje leza tam. Gdy zapisu brak (stary instalator), uzywamy AppData.
        if (folderArg == null && File.Exists(Path.Combine(Dir, "instalator.txt")) && CanWrite(Dir))
        {
            InstalledExe = ExePath;
            if (showFolder) { Process.Start("explorer.exe", "\"" + Dir + "\""); return 0; }
        }
        else if (folderArg == null && File.Exists(Path.Combine(Dir, "instalator.txt")))
        {
            string data = DataDir();
            if (showFolder) { Directory.CreateDirectory(data); Process.Start("explorer.exe", "\"" + data + "\""); return 0; }
            string local = Path.Combine(Path.Combine(data, "starter"), AppName + ".exe");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(local));
                if (!File.Exists(local) || File.GetLastWriteTimeUtc(ExePath) > File.GetLastWriteTimeUtc(local)) File.Copy(ExePath, local, true);
            }
            catch (Exception e) { if (!File.Exists(local)) { Fail("Nie udalo sie przygotowac folderu " + data + ": " + Short(e)); return 1; } }
            var fwd = new List<string>(args); fwd.Add("--folder=" + data); fwd.Add("--z=" + ExePath);
            var pi = new ProcessStartInfo(local, JoinArgs(fwd.ToArray())) { UseShellExecute = false, WorkingDirectory = data };
            using (var p = Process.Start(pi)) { p.WaitForExit(); return p.ExitCode; }
        }
        if (folderArg != null) { Dir = folderArg; Directory.CreateDirectory(Dir); }

        // stara nazwa pliku: zmieniamy na nowa (dzialajacy exe mozna przemianowac)
        if (folderArg == null) try
        {
            string named = Path.Combine(Dir, AppName + ".exe");
            if (string.Equals(Path.GetFileName(ExePath), "DSJ4-Live.exe", StringComparison.OrdinalIgnoreCase) && !File.Exists(named))
            { File.Move(ExePath, named); ExePath = named; }
        }
        catch { }
        try { foreach (var f in Directory.GetFiles(Path.GetDirectoryName(ExePath), "*.old")) { try { File.Delete(f); } catch { } } } catch { }

        if (settings) return SettingsWindow();

        if (consoleOnly) return Core();
        Application.EnableVisualStyles();
        Icon ico = null; try { ico = Icon.ExtractAssociatedIcon(InstalledExe ?? ExePath); } catch { }
        string shownVer = StarterVer;
        try { shownVer = Str(ReadJson(Path.Combine(Dir, "program", "instalacja.json")), "wersja", StarterVer); } catch { }
        Gui = new OknoGlowne(AppName, shownVer, ico);
        Gui.FillSettings = (panel) => BuildSettings(panel, true);
        Gui.Restart = () => { Gui.StopPs(); try { Process.Start(new ProcessStartInfo(InstalledExe ?? ExePath, "") { UseShellExecute = false }); /* z aktualizacja */ } catch { } Gui.Close(); };
        Gui.Shown += (s2, e2) =>
        {
            var th = new Thread(() =>
            {
                int rc = 1;
                try { rc = Core(); } catch (Exception ex) { Line(" Blad: " + ex.Message, ConsoleColor.Red); }
                if (!PsStarted && rc == 0) { try { Gui.BeginInvoke((Action)(() => Gui.Close())); } catch { } }
                else if (!PsStarted) Gui.SetStatus("Program nie wystartował", "Szczegóły w zakładce „Dziennik”.", Color.Gray);
            });
            th.IsBackground = true; th.SetApartmentState(ApartmentState.STA); th.Start();
        };
        Application.Run(Gui);
        return 0;
    }

    static bool PsStarted;

    static int Core()
    {

        Line("==============================================================", ConsoleColor.Cyan);
        Line(" " + AppName + " - starter " + StarterVer, ConsoleColor.Cyan);
        Line("==============================================================", ConsoleColor.Cyan);

        // exe lezy luzem np. na Pulpicie: instalujemy do osobnego folderu DSJ4-Live obok
        if (folderArg == null && InstalledExe == null && !File.Exists(Path.Combine(Dir, "instalator.txt")) && !Directory.Exists(Path.Combine(Dir, "program")) && Directory.GetFileSystemEntries(Dir).Length > 4)
        {
            string target = Path.Combine(Dir, "DSJ4-Live");
            Directory.CreateDirectory(target);
            string newExe = Path.Combine(target, AppName + ".exe");
            File.Copy(ExePath, newExe, true);
            Line(" Instaluje w folderze: " + target, ConsoleColor.White);
            Process.Start(new ProcessStartInfo(newExe, JoinArgs(Args)) { UseShellExecute = false, WorkingDirectory = target });
            return 0;
        }

        // 1. co jest nowego na GitHubie
        Dictionary<string, object> manifest = null;
        Dictionary<string, string> tree = null;
        string commit = null;
        if (!skipUpdate)
        {
            Console.Write(" Sprawdzam aktualizacje... ");
            if (Gui != null) Gui.SetStatus("Sprawdzam aktualizacje…", "", Color.FromArgb(200, 120, 0));
            Exception err = null;
            foreach (var r in new[] { Repo, OldRepo })
            {
                try
                {
                    UseRepo = r; Packed = r == Repo;
                    using (var wc = new Net())
                    {
                        wc.Headers["Accept"] = "application/vnd.github.sha";
                        commit = wc.DownloadString("https://api.github.com/repos/" + UseRepo + "/commits/" + Branch).Trim();
                    }
                    if (commit.Length != 40) throw new Exception("zla odpowiedz GitHuba");
                    manifest = Json.DeserializeObject(Download(Packed ? "u/m.gz" : "aktualizacja/wersja.json", commit, null).Utf8()) as Dictionary<string, object>;
                    if (manifest == null) throw new Exception("zly plik wersji");
                    tree = GetTree(commit);
                    Log("aktualizacja z " + (Packed ? "nowego" : "starego") + " repo, commit " + commit);
                    err = null;
                    break;
                }
                catch (Exception e) { if (err == null) err = e; manifest = null; tree = null; commit = null; }
            }
            if (manifest != null) Line("OK", ConsoleColor.Green);
            else
            {
                Line("nie udalo sie (" + Short(err) + ").", ConsoleColor.Yellow);
                Line(" Uruchamiam wersje, ktora jest na tym komputerze.", ConsoleColor.Yellow);
            }
        }

        // najpierw nowy starter (zanim cokolwiek zapyta), potem reszta plikow
        if (manifest != null && tree != null && !afterSelf)
        {
            try { if (Update(manifest, tree, commit, "", false, Args, true) == 2) return 0; }
            catch (Exception e) { Line(" Nie udalo sie podmienic startera: " + Short(e), ConsoleColor.Yellow); }
        }

        // stary exe bez instalatora (np. stary skrot na Pulpicie), a program jest juz zainstalowany: uruchamiamy zainstalowany
        if (InstalledExe == null && folderArg == null)
        {
            string inst2 = FindInstalledExe();
            if (inst2 != null && !string.Equals(Path.GetFullPath(inst2), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase))
            {
                Line(" Program jest zainstalowany w: " + Path.GetDirectoryName(inst2), ConsoleColor.Green);
                Line(" Uruchamiam zainstalowana wersje. Ten stary plik i jego folder mozesz usunac.", ConsoleColor.Green);
                RemoveShortcutsTo(ExePath);
                var rest2 = new List<string>();
                foreach (var a in Args) if (a != "--po-aktualizacji") rest2.Add(a);
                Process.Start(new ProcessStartInfo(inst2, JoinArgs(rest2.ToArray())) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(inst2) });
                return 0;
            }
        }

        string admin = Str(manifest, "admin", DefaultAdmin);
        string passHash = Str(manifest, "haslo_admina_sha256", DefaultPassHash);

        // 2. pierwsze uruchomienie: kim jestes
        string instPath = Path.Combine(Dir, "program", "instalacja.json");
        string cfgPath = Path.Combine(Dir, "program", "ustawienia.json");
        var inst = ReadJson(instPath);
        string role = Str(inst, "rola", "");
        if (!File.Exists(cfgPath)) MigrateOldInstall();
        if (role != "admin" && role != "gracz")
        {
            string room = null, token = null, key = null;
            bool needRoom = !File.Exists(cfgPath);
            if (needRoom && manifest == null)
            {
                Fail("Pierwsza instalacja wymaga internetu. Sprawdz polaczenie i uruchom DSJ4-Live.exe jeszcze raz.");
                return 1;
            }
            // wybor z kreatora instalatora (plik wybor.txt obok exe w Program Files)
            var pick = ReadPick(Path.Combine(Path.GetDirectoryName(InstalledExe ?? ExePath), "wybor.txt"));
            Log("pierwsze uruchomienie: exe=" + ExePath + " zainstalowany=" + (InstalledExe ?? "-") + " folder=" + Dir + " wybor=" + (pick == null ? "brak" : (pick.ContainsKey("rola") ? pick["rola"] : "?")));
            string pickRole = pick != null && pick.ContainsKey("rola") ? pick["rola"] : "";
            if (pickRole == "admin" || pickRole == "gracz")
            {
                role = pickRole;
                room = pick.ContainsKey("link") ? pick["link"] : "";
                if (needRoom && role == "gracz" && CleanRoom(room) == "") { role = null; }
                else Line(" Wybor z instalatora: " + (role == "admin" ? "admin" : "gracz") + ".", ConsoleColor.Green);
            }
            else role = null;
            if (role == null && !AskRole(admin, passHash, needRoom, consoleOnly, out role, out room)) { Line(" Anulowano.", ConsoleColor.Yellow); return 1; }
            if (needRoom)
            {
                token = LinkParam(room, "token");
                if (role == "admin") key = CleanRoom(LinkParam(room, "k") ?? "");   // stary link admina: ten sam klucz, stary link dziala dalej
                room = CleanRoom(room);
                if (room == "" && role == "admin") { room = NewRoom(); Line(" Utworzono nowy pokoj: " + room, ConsoleColor.Green); }
            }
            Directory.CreateDirectory(Path.Combine(Dir, "program"));
            if (needRoom)
            {
                var cfg = new Dictionary<string, object>();
                string pn = pick != null && pick.ContainsKey("nick") ? pick["nick"] : "", ps = pick != null && pick.ContainsKey("skoczek") ? pick["skoczek"] : "";
                cfg["pokoj"] = room; cfg["serwer"] = "https://ntfy.sh"; cfg["nick"] = pn; cfg["skoczek"] = ps;
                cfg["folder_stats"] = ""; cfg["admin"] = role == "admin" ? "" : admin; cfg["token"] = token ?? "";
                int pk; if (pick != null && pick.ContainsKey("konkursy") && int.TryParse(pick["konkursy"], out pk) && pk > 0) cfg["konkursy_ps"] = pk;
                if (!string.IsNullOrEmpty(key)) cfg["klucz"] = key;
                WriteText(cfgPath, Json.Serialize(cfg));
            }
            inst["rola"] = role;
            WriteText(instPath, Json.Serialize(inst));
            Line(role == "admin" ? " Zapisano: ten komputer to ADMIN." : " Zapisano: ten komputer to GRACZ (admin: " + admin + ").", ConsoleColor.Green);
        }
        ApplyRole(cfgPath, role, admin);
        if (role == "admin") ShowInvite(cfgPath);
        if (InstalledExe == null) MakeShortcuts(); else CleanPortableShortcuts();
        if (InstalledExe != null && role == "admin") Line(" Ustawienia zmienisz w Menu Start: \"" + AppName + " - Setup\".", ConsoleColor.DarkGray);

        // 3. aktualizacja plikow
        if (manifest != null && tree != null)
        {
            try
            {
                int r = Update(manifest, tree, commit, role, afterSelf, Args);
                if (r == 2) return 0;      // exe sie podmienil i uruchomil od nowa
                string ver = Str(manifest, "wersja", "");
                if (ver != "" && Str(inst, "wersja", "") != ver) { inst["wersja"] = ver; inst["rola"] = role; WriteText(instPath, Json.Serialize(inst)); }
                if (Gui != null) Gui.SetVersion(ver);
            }
            catch (Exception e)
            {
                Line(" Aktualizacja przerwana: " + Short(e), ConsoleColor.Yellow);
                Line(" Uruchamiam wersje, ktora jest na tym komputerze.", ConsoleColor.Yellow);
            }
        }

        // 4. start programu
        string ps1 = Path.Combine(Dir, "program", "DSJ4-Live.ps1");
        if (!File.Exists(ps1)) { Fail("Brak pliku program\\DSJ4-Live.ps1. Sprawdz internet i uruchom DSJ4-Live.exe jeszcze raz."); return 1; }
        Line("", ConsoleColor.Gray);
        int code = 1;
        try
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\"" + (pass.Count > 0 ? " " + JoinArgs(pass.ToArray()) : ""));
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Dir;
            if (Gui != null)
            {
                if (!EnsureConfig()) { Line(" Uzupelnij ustawienia (Ustawienia) i uruchom program ponownie.", ConsoleColor.Yellow); return 1; }
                Gui.MyLink = () => { var c = ReadJson(Path.Combine(Dir, "program", "ustawienia.json")); string tk = Str(c, "token", ""); return BoardBase(c) + "?pokoj=" + Uri.EscapeDataString(Str(c, "pokoj", "")) + "&k=" + Str(c, "klucz", "") + (tk != "" ? "&token=" + Uri.EscapeDataString(tk) : ""); };
                Gui.FriendLink = () => { var c = ReadJson(Path.Combine(Dir, "program", "ustawienia.json")); string tk = Str(c, "token", ""); return BoardBase(c) + "?pokoj=" + Uri.EscapeDataString(Str(c, "pokoj", "")) + "&widz=1" + (tk != "" ? "&token=" + Uri.EscapeDataString(tk) : ""); };
                bool adm = role == "admin";
                Gui.BeginInvoke((Action)(() => Gui.SetAdmin(adm)));
                Gui.BeginInvoke((Action)(() => Gui.StartPs(psi)));
                // nakladka na ekran gry (do pobicia, skok rywala, tabelka) - wlaczniki w Ustawieniach
                var ncfg = ReadJson(Path.Combine(Dir, "program", "ustawienia.json"));
                bool nOn = Str(ncfg, "nakladka", "True").ToLowerInvariant() != "false" || Str(ncfg, "nakladka_rywal", "True").ToLowerInvariant() != "false" || Str(ncfg, "nakladka_pasek", "True").ToLowerInvariant() != "false" || Str(ncfg, "nakladka_zapis", "True").ToLowerInvariant() != "false" || Str(ncfg, "nakladka_tabela", "pelna") != "wylaczona";
                // blokada "Kontynuuj" do czasu eksportu statystyk (wlacza ja program, gdy auto-eksport i ta opcja sa wlaczone)
                if ((Str(ncfg, "blokada_kontynuuj", "True").ToLowerInvariant() != "false" && Str(ncfg, "auto_eksport", "True").ToLowerInvariant() != "false") || Str(ncfg, "blokada_skok", "True").ToLowerInvariant() != "false"
                    || (Str(ncfg, "blokada_rywal", "True").ToLowerInvariant() != "false" && Str(ncfg, "auto_eksport", "True").ToLowerInvariant() != "false"))
                    Gui.BeginInvoke((Action)(() => Blokada.Start(Gui)));
                if (nOn) Gui.BeginInvoke((Action)(() => Nakladka.Start(Gui, ncfg)));
                else Line(" Nakladka na ekran gry: wylaczona w Ustawieniach.", ConsoleColor.DarkGray);
                PsStarted = true;
                return 0;
            }
            using (var p = Process.Start(psi)) { p.WaitForExit(); code = p.ExitCode; }
        }
        catch (Exception e) { Line(" Nie udalo sie uruchomic PowerShella: " + Short(e), ConsoleColor.Red); }
        Pause();
        return code;
    }

    // ------------------------------------------------------------------ aktualizacja
    static int Update(Dictionary<string, object> manifest, Dictionary<string, string> tree, string commit, string role, bool afterSelf, string[] args, bool exeOnly = false)
    {
        var files = manifest.ContainsKey("pliki") ? manifest["pliki"] as object[] : null;
        if (files == null) return 0;
        var todo = new List<Dictionary<string, object>>();
        Dictionary<string, object> exeEntry = null;
        foreach (var o in files)
        {
            var f = o as Dictionary<string, object>;
            if (f == null) continue;
            string rola = Str(f, "rola", "");
            if (rola != "" && rola != role) continue;
            string src = Str(f, "zrodlo", ""), dst = Str(f, "plik", "");
            if (src == "" || !tree.ContainsKey(src)) continue;
            string want = Packed ? Str(f, "sha", "") : tree[src];   // skrot pliku po rozpakowaniu
            if (want == "") continue;
            bool isExe = Str(f, "exe", "") == "True" || Str(f, "exe", "") == "true";
            string local = isExe ? ExePath : Path.Combine(Dir, dst.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(local))
            {
                if (Str(f, "tylko_gdy_brak", "").ToLowerInvariant() == "true") continue;   // np. douczone wzorce wiatru
                if (BlobSha(File.ReadAllBytes(local)) == want) continue;
            }
            f["_local"] = local;
            if (isExe) { if (!afterSelf) exeEntry = f; } else todo.Add(f);
        }
        if (exeOnly) { if (exeEntry == null) return 0; todo.Clear(); }
        if (exeEntry == null && todo.Count == 0)
        {
            Line(" Masz najnowsza wersje (" + Str(manifest, "wersja", "?") + ").", ConsoleColor.Green);
            return 0;
        }

        Line("", ConsoleColor.Gray);
        Line(" Jest nowa wersja: " + Str(manifest, "wersja", "?") + ". Instaluje...", ConsoleColor.Yellow);
        var news = manifest.ContainsKey("opis") ? manifest["opis"] as object[] : null;
        if (news != null) foreach (var n in news) Line("   - " + Ascii(Convert.ToString(n)), ConsoleColor.White);

        if (exeEntry != null)
        {
            byte[] data = Download(Str(exeEntry, "zrodlo", ""), commit, tree, Str(exeEntry, "sha", ""));
            string fresh = ExePath + ".new", old = ExePath + ".old";
            File.WriteAllBytes(fresh, data);
            if (File.Exists(old)) File.Delete(old);
            File.Move(ExePath, old);          // dzialajacy exe mozna przemianowac, ale nie nadpisac
            File.Move(fresh, ExePath);
            Line("   OK  DSJ4-Live.exe (starter uruchomi sie od nowa)", ConsoleColor.Green);
            var rest = new List<string>(args); rest.Add("--po-aktualizacji");
            Process.Start(new ProcessStartInfo(ExePath, JoinArgs(rest.ToArray())) { UseShellExecute = false, WorkingDirectory = Dir });
            return 2;
        }

        int ok = 0, bad = 0;
        foreach (var f in todo)
        {
            string dst = Str(f, "plik", ""), local = Str(f, "_local", "");
            try
            {
                byte[] data = Download(Str(f, "zrodlo", ""), commit, tree, Str(f, "sha", ""));
                Directory.CreateDirectory(Path.GetDirectoryName(local));
                string tmp = local + ".pobieranie";
                File.WriteAllBytes(tmp, data);
                if (File.Exists(local)) File.Delete(local);
                File.Move(tmp, local);
                Line("   OK  " + dst, ConsoleColor.Green); ok++;
            }
            catch (Exception e) { Line("   BLAD " + dst + ": " + Short(e), ConsoleColor.Red); bad++; }
        }
        if (bad == 0) Line(" Zainstalowano wersje " + Str(manifest, "wersja", "?") + ".", ConsoleColor.Green);
        else Line(" Nie wszystko sie pobralo (" + bad + " plik/i). Sprobuje znowu przy nastepnym uruchomieniu.", ConsoleColor.Yellow);
        return bad == 0 ? 1 : 0;
    }

    static byte[] Download(string src, string commit, Dictionary<string, string> tree, string sha = "")
    {
        string url = "https://raw.githubusercontent.com/" + UseRepo + "/" + commit + "/" + src;
        byte[] data;
        using (var wc = new Net()) data = wc.DownloadData(url);
        if (tree != null && tree.ContainsKey(src) && BlobSha(data) != tree[src]) throw new Exception("plik pobral sie niepelny");
        if (src.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) data = Gunzip(data);
        if (Packed && !string.IsNullOrEmpty(sha) && BlobSha(data) != sha) throw new Exception("plik po rozpakowaniu sie nie zgadza");
        return data;
    }

    static byte[] Gunzip(byte[] data)
    {
        using (var inp = new GZipStream(new MemoryStream(data), CompressionMode.Decompress))
        using (var outp = new MemoryStream())
        {
            inp.CopyTo(outp);
            return outp.ToArray();
        }
    }

    // stary adres tablicy (sprzed przeprowadzki) zamieniamy na nowy
    public static string FixBoard(string b)
    {
        if (string.IsNullOrEmpty(b)) return b;
        return b.IndexOf("dawidek-dj.github.io/dsj4-live", StringComparison.OrdinalIgnoreCase) >= 0 ? BoardUrl : b;
    }

    static Dictionary<string, string> GetTree(string commit)
    {
        string s;
        using (var wc = new Net()) s = wc.DownloadString("https://api.github.com/repos/" + UseRepo + "/git/trees/" + commit + "?recursive=1");
        var d = Json.DeserializeObject(s) as Dictionary<string, object>;
        var res = new Dictionary<string, string>();
        foreach (var o in (object[])d["tree"])
        {
            var e = o as Dictionary<string, object>;
            if (e != null && Str(e, "type", "") == "blob") res[Str(e, "path", "")] = Str(e, "sha", "");
        }
        return res;
    }

    // ten sam skrot co w gicie: sha1("blob <dlugosc>\0" + zawartosc)
    static string BlobSha(byte[] data)
    {
        byte[] head = Encoding.ASCII.GetBytes("blob " + data.Length + "\0");
        using (var sha = SHA1.Create())
        {
            sha.TransformBlock(head, 0, head.Length, null, 0);
            sha.TransformFinalBlock(data, 0, data.Length);
            return Hex(sha.Hash);
        }
    }

    // ------------------------------------------------------------------ rola gracza
    static void ApplyRole(string cfgPath, string role, string admin)
    {
        if (!File.Exists(cfgPath)) return;
        try
        {
            string txt = File.ReadAllText(cfgPath, Encoding.UTF8);
            var cfg = Json.DeserializeObject(txt) as Dictionary<string, object>;
            if (cfg == null) return;
            string nick = Str(cfg, "nick", ""), cur = Str(cfg, "admin", "");
            string want = cur;
            if (role == "admin") want = nick;                         // pusto: program sam wpisze nick
            else if (cur == "" || cur == nick) want = admin;          // gracz nigdy nie jest adminem
            if (want == cur && cfg.ContainsKey("admin")) return;
            cfg["admin"] = want;
            WriteText(cfgPath, Json.Serialize(cfg));
        }
        catch (Exception e) { Line(" Nie udalo sie poprawic ustawienia.json: " + Short(e), ConsoleColor.Yellow); }
    }

    // poprzednia instalacja (folder ze START.bat) gdzies na Pulpicie/w Dokumentach: przenosimy ustawienia, link zostaje ten sam
    static void MigrateOldInstall()
    {
        try
        {
            var roots = new List<string>();
            foreach (var sf in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.UserProfile })
            { try { string r = Environment.GetFolderPath(sf); if (!string.IsNullOrEmpty(r)) roots.Add(r); } catch { } }
            string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(up))
                foreach (var sub in new[] { "Downloads", "Pobrane", "OneDrive\\Pulpit", "OneDrive\\Desktop", "OneDrive\\Dokumenty", "OneDrive\\Documents" }) roots.Add(Path.Combine(up, sub));
            string parent = Path.GetDirectoryName(Dir);
            if (!string.IsNullOrEmpty(parent) && InstalledExe == null) roots.Add(parent);
            string best = null; DateTime bestT = DateTime.MinValue;
            string subDir = Path.Combine(Dir, "DSJ4-Live");
            if (InstalledExe != null && File.Exists(Path.Combine(Path.Combine(subDir, "program"), "ustawienia.json"))) { best = subDir; bestT = DateTime.MaxValue; }
            try
            {
                string ad = DataDir(), adc = Path.Combine(Path.Combine(ad, "program"), "ustawienia.json");
                if (best == null && InstalledExe != null && !string.Equals(Path.GetFullPath(ad).TrimEnd('\\', '/'), Path.GetFullPath(Dir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
                    && File.Exists(adc) && Str(ReadJson(adc), "pokoj", "") != "") { best = ad; bestT = DateTime.MaxValue; }
            }
            catch { }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                var dirs = new List<string>();
                try
                {
                    foreach (var d1 in Directory.GetDirectories(root))
                    {
                        dirs.Add(d1);
                        try { dirs.AddRange(Directory.GetDirectories(d1)); } catch { }
                    }
                }
                catch { continue; }
                foreach (var d in dirs)
                {
                    if (!seen.Add(d) || string.Equals(Path.GetFullPath(d).TrimEnd('\\', '/'), Path.GetFullPath(Dir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) continue;
                    string c = Path.Combine(Path.Combine(d, "program"), "ustawienia.json");
                    if (!File.Exists(c)) continue;
                    var cfg = ReadJson(c);
                    if (Str(cfg, "pokoj", "") == "") continue;
                    DateTime t = File.GetLastWriteTimeUtc(c);
                    if (t > bestT) { bestT = t; best = d; }
                }
            }
            if (best == null) return;
            string dst = Path.Combine(Dir, "program");
            Directory.CreateDirectory(dst);
            foreach (var f in new[] { "ustawienia.json", "wiatr_wzorce.txt", "opcje.json", "licznik.json", "instalacja.json" })
            {
                string src = Path.Combine(Path.Combine(best, "program"), f);
                if (File.Exists(src) && !File.Exists(Path.Combine(dst, f))) File.Copy(src, Path.Combine(dst, f));
            }
            Line(" Znalazlem poprzednia instalacje: " + best, ConsoleColor.Green);
            Log("przeniesiono ustawienia z " + best);
            if (string.Equals(best, subDir, StringComparison.OrdinalIgnoreCase))     // podfolder zrobiony omylkowo przez wersje 13.12.2026-9
            {
                RemoveShortcutsTo(Path.Combine(subDir, AppName + ".exe"));
                try { Directory.Delete(subDir, true); } catch { }
            }
            Line(" Przenioslem z niej ustawienia (pokoj, nick, Twoj link do tablicy).", ConsoleColor.Green);
        }
        catch (Exception e) { Line(" (nie udalo sie przeszukac starych instalacji: " + Short(e) + ")", ConsoleColor.DarkGray); }
    }

    // skrot w Menu Start (wyszukiwarka Windows go znajduje) i na Pulpicie; poprawiany, gdy exe zmieni miejsce
    static void MakeShortcuts()
    {
        if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
        try
        {
            // skrot do okna Ustawienia w Menu Start
            string menuS = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string sl = Path.Combine(menuS, AppName + " - Setup.lnk");
            Type ts = Type.GetTypeFromProgID("WScript.Shell");
            if (ts != null && !string.IsNullOrEmpty(menuS))
            {
                object sh = Activator.CreateInstance(ts);
                object sc2 = ts.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { sl });
                Type st2 = sc2.GetType();
                if (!string.Equals(Convert.ToString(st2.InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc2, null)), ExePath, StringComparison.OrdinalIgnoreCase))
                {
                    st2.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc2, new object[] { ExePath });
                    st2.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc2, new object[] { "--ustawienia" });
                    st2.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc2, new object[] { Dir });
                    st2.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc2, new object[] { ExePath + ",0" });
                    st2.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc2, null);
                }
            }
        }
        catch { }
        try
        {
            string menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            bool first = !File.Exists(Path.Combine(menu, AppName + ".lnk"));
            foreach (var folder in new[] { menu, desk })
            {
                if (string.IsNullOrEmpty(folder)) continue;
                string lnk = Path.Combine(folder, AppName + ".lnk");
                if (folder == desk && !first && !File.Exists(lnk)) continue;   // skasowany z Pulpitu: nie wciskamy go znowu
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type st = sc.GetType();
                string cur = Convert.ToString(st.InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null));
                if (string.Equals(cur, ExePath, StringComparison.OrdinalIgnoreCase)) continue;
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { ExePath });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Dir });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { ExePath + ",0" });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "Wyniki na zywo z Deluxe Ski Jump 4" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Line(" Skrot \"" + AppName + "\" jest w " + (folder == menu ? "Menu Start" : "na Pulpicie") + ".", ConsoleColor.Green);
            }
        }
        catch (Exception e) { Line(" (nie udalo sie zrobic skrotu: " + Short(e) + ")", ConsoleColor.DarkGray); }
    }

    // ------------------------------------------------------------------ okno Ustawienia
    static string BoardBase(Dictionary<string, object> cfg)
    {
        string b = FixBoard(Str(cfg, "tablica", ""));
        return (b == "" || b == "lokalna") ? BoardUrl : b.TrimEnd('/') + "/";
    }

    static int SettingsWindow()
    {
        string cfgPath = Path.Combine(Dir, "program", "ustawienia.json");
        Application.EnableVisualStyles();
        if (!File.Exists(cfgPath))
        {
            MessageBox.Show("Najpierw uruchom program " + AppName + " i dokończ pierwsze uruchomienie.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }
        var f = new Form { Text = AppName + " – ustawienia", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterScreen, Font = new Font("Segoe UI", 9.5f), ClientSize = new Size(560, 570) };
        try { f.Icon = Icon.ExtractAssociatedIcon(InstalledExe ?? ExePath); } catch { }
        BuildSettings(f, false);
        f.ShowDialog();
        return 0;
    }

    // wspolny formularz ustawien: okno Setup (embedded=false) i zakladka "Ustawienia" w oknie programu (embedded=true).
    // Oba czytaja i zapisuja ten sam plik program\ustawienia.json, wiec nic nie trzeba synchronizowac.
    static void BuildSettings(Control f, bool embedded)
    {
        string cfgPath = Path.Combine(Dir, "program", "ustawienia.json");
        if (!File.Exists(cfgPath))
        {
            f.Controls.Add(new Label { Text = "Ustawienia pojawią się tu po pierwszym uruchomieniu programu.", Left = 16, Top = 16, Width = 500, Height = 40, ForeColor = Color.DimGray });
            return;
        }
        var cfg = ReadJson(cfgPath);
        var inst = ReadJson(Path.Combine(Dir, "program", "instalacja.json"));
        bool isAdmin = Str(inst, "rola", "") == "admin";
        Func<IWin32Window> owner = () => f.FindForm();
        // uklad jak w "Deluxe Ski Jump 4 Setup": pola w ramkach z podpisem (Gracz, Tablica wyników, Gra, Zrzuty i powtórki)
        int y = 10, gTop = 0;
        string gTitle = null;
        Action<string> groupStart = (title) => { gTitle = title; gTop = y; y += 24; };
        Action groupEnd = () =>
        {
            var g = new GroupBox { Text = gTitle, Left = 10, Top = gTop, Width = 540, Height = y - gTop + 6 };
            f.Controls.Add(g); g.SendToBack(); y += 16;
        };
        Func<string, TextBox> row = (label) =>
        {
            f.Controls.Add(new Label { Text = label, Left = 24, Top = y + 3, Width = 196, BackColor = Color.Transparent });
            var t = new TextBox { Left = 224, Top = y, Width = 310 };
            f.Controls.Add(t); y += 30; return t;
        };
        Func<string, string, bool, CheckBox> chk = (key, label, def) =>
        {
            string v = Str(cfg, key, def ? "True" : "False");
            var c = new CheckBox { Text = label, Left = 24, Top = y, Width = 505, Checked = v.ToLowerInvariant() != "false" };
            f.Controls.Add(c); y += 26; return c;
        };

        groupStart("Gracz");
        f.Controls.Add(new Label { Text = "Rola na tym komputerze: " + (isAdmin ? "ADMIN" : "gracz (admin: " + Str(cfg, "admin", "") + ")"), Left = 24, Top = y, Width = 505, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
        y += 26;
        var tNick = row("Twoja nazwa na tablicy:"); tNick.Text = Str(cfg, "nick", "");
        var tJumper = row("Skoczek (dokładnie jak w grze):"); tJumper.Text = Str(cfg, "skoczek", "");
        groupEnd();

        groupStart("Tablica wyników");
        var tRoom = row("Pokój (kod albo link):"); tRoom.Text = Str(cfg, "pokoj", "");
        var tComps = row("Konkursów w sezonie:"); tComps.Text = Str(cfg, "konkursy_ps", ""); tComps.Width = 70;
        var tToken = row("Token serwera (opcjonalnie):"); tToken.Text = Str(cfg, "token", "");
        Func<string> myLink = () =>
        {
            string tok = tToken.Text.Trim();
            return BoardBase(cfg) + "?pokoj=" + Uri.EscapeDataString(CleanRoom(tRoom.Text)) + "&k=" + Str(cfg, "klucz", "") + (tok != "" ? "&token=" + Uri.EscapeDataString(tok) : "");
        };
        Func<string> friendLink = () =>
        {
            string tok = tToken.Text.Trim();
            return BoardBase(cfg) + "?pokoj=" + Uri.EscapeDataString(CleanRoom(tRoom.Text)) + "&widz=1" + (tok != "" ? "&token=" + Uri.EscapeDataString(tok) : "");
        };
        y += 2;
        var bMy = new Button { Text = "Kopiuj mój link do tablicy", Left = 24, Top = y, Width = 250, Height = 30 };
        bMy.Click += (s, e) => { try { Clipboard.SetText(myLink()); MessageBox.Show(owner(), "Skopiowano. To Twój prywatny link, nie wysyłaj go nikomu.", AppName); } catch { } };
        f.Controls.Add(bMy);
        var bFr = new Button { Text = "Kopiuj link dla kolegi", Left = 284, Top = y, Width = 250, Height = 30 };
        bFr.Click += (s, e) => { try { Clipboard.SetText(friendLink()); MessageBox.Show(owner(), "Skopiowano link dla kolegi (bez Twojego klucza).", AppName); } catch { } };
        f.Controls.Add(bFr);
        y += 36;
        groupEnd();

        groupStart("Gra");
        var tStats = row("Folder Stats gry:"); tStats.Text = Str(cfg, "folder_stats", ""); tStats.Width = 220;
        var bStats = new Button { Text = "Wybierz…", Left = 449, Top = tStats.Top - 1, Width = 85, Height = 26 };
        bStats.Click += (s, e) => { using (var d = new FolderBrowserDialog { SelectedPath = tStats.Text }) if (d.ShowDialog(owner()) == DialogResult.OK) tStats.Text = d.SelectedPath; };
        f.Controls.Add(bStats);
        var cQual = chk("kwalifikacje", "Konkursy z kwalifikacjami (pierwszy skok to kwalifikacje)", true);
        var cExport = chk("auto_eksport", "Program sam klika „Eksportuj statystyki” na ekranie wyników", true);
        var cBlock = chk("blokada_kontynuuj", "Blokuj „Kontynuuj”, dopóki statystyki nie są wyeksportowane (ramka Eksportuj miga)", true);
        var cBlockJ = chk("blokada_skok", "Po skoku blokuj wyjście z ekranu skoku, dopóki wynik nie trafi na tablicę", true);
        var cBlockR = chk("blokada_rywal", "Po konkursie blokuj „Kontynuuj”, dopóki kolega nie skończy tego konkursu (5 kliknięć = pomiń)", true);
        groupEnd();

        groupStart("Zrzuty i powtórki");
        var cShots = chk("zrzuty", "Zrzut ekranu po skoku", true);
        var cReplay = chk("powtorka", "Powtórka skoku (krótkie wideo)", true);
        var tFps = row("Klatek powtórki na sekundę:"); tFps.Text = Str(cfg, "powtorka_kl_s", "12"); tFps.Width = 70;
        groupEnd();

        groupStart("Nakładka na ekran gry");
        var cBeat = chk("nakladka", "„Do pobicia: … m” na belce i w locie", true);
        var cRival = chk("nakladka_rywal", "Wynik rywala u góry ekranu po jego skoku (kto kogo wyprzedził)", true);
        var cPill = chk("nakladka_pasek", "Pasek u góry: czy rywal już skoczył w tej serii i z jakim wynikiem", true);
        var cNote = chk("nakladka_zapis", "Napis u góry „Zapisano na tablicy” po skoku i po eksporcie", true);
        f.Controls.Add(new Label { Text = "Tabelka „Ty vs rywal” (belka, po skoku, ekran wyników):", Left = 24, Top = y + 3, Width = 330, BackColor = Color.Transparent });
        var cTable = new ComboBox { Left = 360, Top = y, Width = 174, DropDownStyle = ComboBoxStyle.DropDownList };
        cTable.Items.AddRange(new object[] { "pełna", "zwinięta (jedna linia)", "wyłączona" });
        string tv = Str(cfg, "nakladka_tabela", "pelna");
        cTable.SelectedIndex = tv == "zwinieta" ? 1 : tv == "wylaczona" ? 2 : 0;
        f.Controls.Add(cTable); y += 30;
        f.Controls.Add(new Label { Text = "Przezroczysta, nie da się jej kliknąć i nic nie zmienia w grze. Obciążenie widać w zakładce Dziennik.", Left = 24, Top = y, Width = 505, Height = 20, ForeColor = Color.DimGray, BackColor = Color.Transparent });
        y += 22;
        groupEnd();

        f.Controls.Add(new Label { Left = 16, Top = y - 6, Width = 525, Height = 54, ForeColor = Color.DimGray,
            Text = (embedded ? "Po zapisaniu program sam uruchomi się ponownie. " : "Zmiany zadziałają po ponownym uruchomieniu programu. ") + "Nazwę i pokój zmieniajcie najlepiej między sezonami: wyniki są zapisane pod nazwą gracza, a pokój musi być ten sam u obu graczy." });
        Button ok;
        if (embedded)
        {
            ok = new Button { Text = "Zapisz i uruchom ponownie", Left = 340, Top = y + 52, Width = 210, Height = 32 };
            f.Controls.Add(ok);
            f.Controls.Add(new Label { Left = 16, Top = y + 92, Width = 10, Height = 10 }); // margines przy przewijaniu
        }
        else
        {
            var form = (Form)f;
            form.ClientSize = new Size(560, y + 100);
            ok = new Button { Text = "Zapisz", Left = 360, Top = f.ClientSize.Height - 46, Width = 90, Height = 32 };
            var cancel = new Button { Text = "Anuluj", Left = 460, Top = f.ClientSize.Height - 46, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            f.Controls.Add(ok); f.Controls.Add(cancel); form.AcceptButton = ok; form.CancelButton = cancel;
        }

        ok.Click += (s, e) =>
        {
            string nick = tNick.Text.Trim(), room = CleanRoom(tRoom.Text);
            int comps, fps;
            if (nick == "") { MessageBox.Show(owner(), "Wpisz swoją nazwę na tablicy.", AppName); return; }
            if (room == "") { MessageBox.Show(owner(), "Wpisz kod pokoju albo wklej link.", AppName); return; }
            if (!int.TryParse(tComps.Text.Trim(), out comps) || comps < 0 || comps > 500) { MessageBox.Show(owner(), "Liczba konkursów w sezonie musi być liczbą, np. 25.", AppName); return; }
            if (!int.TryParse(tFps.Text.Trim(), out fps) || fps < 4 || fps > 20) { MessageBox.Show(owner(), "Klatek na sekundę: liczba od 4 do 20.", AppName); return; }
            string linkTok = LinkParam(tRoom.Text, "token");
            if (!string.IsNullOrEmpty(linkTok) && tToken.Text.Trim() == "") tToken.Text = linkTok;
            var warn = new List<string>();
            if (nick != Str(cfg, "nick", "")) warn.Add("Zmieniasz nazwę na tablicy: wcześniejsze wyniki zostaną pod starą nazwą.");
            if (room != Str(cfg, "pokoj", "")) warn.Add("Zmieniasz pokój: drugi gracz musi mieć ten sam pokój, a Twój link do tablicy się zmieni.");
            if (warn.Count > 0 && MessageBox.Show(owner(), string.Join("\n\n", warn.ToArray()) + "\n\nZapisać?", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            cfg["nick"] = nick;
            cfg["skoczek"] = tJumper.Text.Trim();
            cfg["pokoj"] = room;
            cfg["konkursy_ps"] = comps;
            cfg["folder_stats"] = tStats.Text.Trim().Trim('"');
            cfg["token"] = tToken.Text.Trim();
            cfg["kwalifikacje"] = cQual.Checked;
            cfg["auto_eksport"] = cExport.Checked;
            cfg["blokada_kontynuuj"] = cBlock.Checked;
            cfg["blokada_skok"] = cBlockJ.Checked;
            cfg["blokada_rywal"] = cBlockR.Checked;
            cfg["zrzuty"] = cShots.Checked;
            cfg["powtorka"] = cReplay.Checked;
            cfg["powtorka_kl_s"] = fps;
            cfg["nakladka"] = cBeat.Checked;
            cfg["nakladka_rywal"] = cRival.Checked;
            cfg["nakladka_pasek"] = cPill.Checked;
            cfg["nakladka_zapis"] = cNote.Checked;
            cfg["nakladka_tabela"] = cTable.SelectedIndex == 1 ? "zwinieta" : cTable.SelectedIndex == 2 ? "wylaczona" : "pelna";
            if (isAdmin) cfg["admin"] = nick;
            try { WriteText(cfgPath, Json.Serialize(cfg)); }
            catch (Exception ex) { MessageBox.Show(owner(), "Nie udało się zapisać: " + ex.Message, AppName); return; }
            if (embedded && Gui != null && Gui.Restart != null)
            {
                MessageBox.Show(owner(), "Zapisano. Program uruchomi się teraz ponownie z nowymi ustawieniami.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Gui.Restart();
                return;
            }
            bool running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(InstalledExe ?? ExePath)).Length > (embedded ? 0 : 1);
            MessageBox.Show(owner(), running ? "Zapisano. W oknie programu kliknij „Uruchom ponownie”, żeby zmiany zadziałały." : "Zapisano. Zmiany zadziałają przy następnym uruchomieniu programu.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (!embedded) ((Form)f).DialogResult = DialogResult.OK;
        };
    }

    // program w tle nie moze o nic pytac: przed startem musza byc nazwa, skoczek, liczba konkursow i folder Stats
    static bool EnsureConfig()
    {
        string cfgPath = Path.Combine(Dir, "program", "ustawienia.json");
        for (int tries = 0; tries < 3; tries++)
        {
            var cfg = ReadJson(cfgPath);
            bool changed = false;
            string fs = Str(cfg, "folder_stats", "");
            if (fs == "" || !Directory.Exists(fs))
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string found = null;
                foreach (var b in new[] { docs, Path.Combine(home, "Documents"), Path.Combine(home, "OneDrive\\Dokumenty"), Path.Combine(home, "OneDrive\\Documents") })
                { string pth = Path.Combine(b, "Deluxe Ski Jump 4\\Stats"); if (Directory.Exists(pth)) { found = pth; break; } }
                if (found == null) { found = Path.Combine(docs, "Deluxe Ski Jump 4\\Stats"); try { Directory.CreateDirectory(found); } catch { } }
                cfg["folder_stats"] = found; changed = true;
            }
            if (!cfg.ContainsKey("konkursy_ps")) { cfg["konkursy_ps"] = 0; changed = true; }
            if (changed) WriteText(cfgPath, Json.Serialize(cfg));
            if (Str(cfg, "nick", "") != "" && Str(cfg, "skoczek", "") != "") return true;
            Gui.Invoke((Action)(() =>
            {
                MessageBox.Show(Gui, "Uzupełnij swoją nazwę na tablicy i skoczka (dokładnie jak w grze).", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                SettingsWindow();
            }));
        }
        return false;
    }

    static Dictionary<string, string> ReadPick(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var d = new Dictionary<string, string>();
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i > 0) d[line.Substring(0, i).Trim().TrimStart('\uFEFF')] = line.Substring(i + 1).Trim();
            }
            return d;
        }
        catch { return null; }
    }

    static string FindInstalledExe()
    {
        if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry32, Microsoft.Win32.RegistryView.Registry64 })
        {
            try
            {
                using (var hk = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view))
                using (var k = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\DSJ4Live"))
                {
                    if (k == null) continue;
                    string loc = Convert.ToString(k.GetValue("InstallLocation"));
                    if (string.IsNullOrEmpty(loc)) continue;
                    string exe = Path.Combine(loc, AppName + ".exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch { }
        }
        return null;
    }

    static void RemoveShortcutsTo(string target)
    {
        try
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            object shell = Activator.CreateInstance(t);
            foreach (var sf in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
                foreach (var nm in new[] { AppName + ".lnk", AppName + " - Setup.lnk" })
                {
                    string lnk = Path.Combine(Environment.GetFolderPath(sf), nm);
                    if (!File.Exists(lnk)) continue;
                    object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                    string cur = Convert.ToString(sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null));
                    if (string.Equals(cur, target, StringComparison.OrdinalIgnoreCase)) File.Delete(lnk);
                }
        }
        catch { }
    }

    static void Log(string msg)
    {
        try
        {
            string d = Path.Combine(Dir, "program"); Directory.CreateDirectory(d);
            File.AppendAllText(Path.Combine(d, "dziennik-startera.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + StarterVer + " " + msg + "\r\n", new UTF8Encoding(false));
        }
        catch { }
    }

    static bool CanWrite(string dir)
    {
        try { string t = Path.Combine(dir, ".zapis-test"); File.WriteAllText(t, "x"); File.Delete(t); return true; }
        catch { return false; }
    }

    static string DataDir()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
    }

    // po instalacji: stare skroty z wersji bez instalatora (Menu Start i Pulpit uzytkownika) usuwamy, zeby nie bylo dwoch
    static void CleanPortableShortcuts()
    {
        if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
        try
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            object shell = Activator.CreateInstance(t);
            foreach (var sf in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
            {
                foreach (var nm in new[] { AppName + ".lnk", AppName + " - Setup.lnk" }) {
                string lnk = Path.Combine(Environment.GetFolderPath(sf), nm);
                if (!File.Exists(lnk)) continue;
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                string cur = Convert.ToString(sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null));
                if (!string.Equals(cur, InstalledExe, StringComparison.OrdinalIgnoreCase)) { File.Delete(lnk); Line(" Usunalem stary skrot: " + lnk, ConsoleColor.DarkGray); }
                }
            }
        }
        catch { }
    }

    static string NewRoom()
    {
        var b = new byte[4];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
        return "dsj4-" + Hex(b);
    }

    static string LinkParam(string link, string name)
    {
        if (string.IsNullOrEmpty(link)) return null;
        int q = link.IndexOf('?'); if (q < 0) return null;
        foreach (var part in link.Substring(q + 1).Split('&'))
        {
            int e = part.IndexOf('=');
            if (e > 0 && part.Substring(0, e) == name) { try { return Uri.UnescapeDataString(part.Substring(e + 1).Replace('+', ' ')).Trim(); } catch { return null; } }
        }
        return null;
    }

    // admin widzi w oknie link, ktory wysyla koledze do pierwszej instalacji (bez swojego klucza)
    static void ShowInvite(string cfgPath)
    {
        var cfg = ReadJson(cfgPath);
        string room = Str(cfg, "pokoj", ""), token = Str(cfg, "token", "");
        if (room == "") return;
        string board = FixBoard(Str(cfg, "tablica", ""));
        if (board == "" || board == "lokalna") board = BoardUrl;
        string link = board.TrimEnd('/') + "/?pokoj=" + Uri.EscapeDataString(room) + "&widz=1" + (token != "" ? "&token=" + Uri.EscapeDataString(token) : "");
        Line(" Link dla kolegi do instalacji (zapisany tez w pliku LINK-DLA-KOLEGI.txt):", ConsoleColor.White);
        Line(" " + link, ConsoleColor.Yellow);
        try
        {
            string text = "Ten link wyslij koledze. Wkleja go przy pierwszym uruchomieniu programu\r\n" +
                "Deluxe Ski Jump 4 - Live w okienku \"Kim jestes?\". Nie ma w nim Twojego klucza admina.\r\n" +
                "Ten sam link jest na tablicy w panelu admina jako \"Link dla widzow\".\r\n\r\n" + link + "\r\n";
            string mine = Path.Combine(Dir, "LINK-DLA-KOLEGI.txt");
            bool firstTime = !File.Exists(mine);
            WriteText(mine, text);
            if (InstalledExe != null && firstTime)      // folder programu jest ukryty w AppData: za pierwszym razem kopia na Pulpit
            {
                string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrEmpty(desk) && Directory.Exists(desk)) WriteText(Path.Combine(desk, "LINK-DLA-KOLEGI.txt"), text);
            }
        }
        catch { }
    }

    static bool CheckPass(string pass, string hash)
    {
        using (var sha = SHA256.Create())
            return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(PassSalt + pass.Trim()))) == hash.ToLowerInvariant();
    }

    static bool AskRole(string admin, string hash, bool needRoom, bool consoleOnly, out string role, out string room)
    {
        if (!consoleOnly)
        {
            try
            {
                if (Gui != null)
                {
                    string r1 = null, r2 = null; bool okr = false;
                    Gui.Invoke((Action)(() => { okr = AskRoleWindow(admin, hash, needRoom, out r1, out r2); }));
                    role = r1; room = r2; return okr;
                }
                return AskRoleWindow(admin, hash, needRoom, out role, out room);
            }
            catch (Exception e) { Line(" (okienko niedostepne: " + Short(e) + ")", ConsoleColor.DarkGray); }
        }
        return AskRoleConsole(admin, hash, needRoom, out role, out room);
    }

    static bool AskRoleConsole(string admin, string hash, bool needRoom, out string role, out string room)
    {
        role = null; room = null;
        Line("", ConsoleColor.Gray);
        Line(" === Pierwsze uruchomienie: kim jestes? ===", ConsoleColor.Cyan);
        Line("  1 = gracz", ConsoleColor.White);
        Line("  2 = admin (" + admin + ", wymaga hasla)", ConsoleColor.White);
        while (true)
        {
            Console.Write(" Wpisz 1 albo 2: ");
            string a = Console.ReadLine();
            if (a == null) return false;
            a = a.Trim();
            if (a == "1") { role = "gracz"; break; }
            if (a == "2")
            {
                Console.Write(" Haslo admina: ");
                string p = Console.ReadLine() ?? "";
                if (CheckPass(p, hash)) { role = "admin"; break; }
                Line(" Zle haslo.", ConsoleColor.Red);
            }
        }
        if (needRoom && role == "admin")
        {
            Console.Write(" Masz juz pokoj? Wklej link tablicy (Enter = nowy pokoj): ");
            room = (Console.ReadLine() ?? "").Trim();
        }
        else if (needRoom)
        {
            while (string.IsNullOrEmpty(CleanRoom(room)))
            {
                Console.Write(" Wklej link od admina (link dla kolegi z okna jego programu): ");
                room = Console.ReadLine();
                if (room == null) return false;
                room = room.Trim();
            }
        }
        return true;
    }

    static string CleanRoom(string s)
    {
        s = (s ?? "").Trim();
        int i = s.IndexOf("pokoj=");
        if (i >= 0) { s = s.Substring(i + 6); int amp = s.IndexOf('&'); if (amp >= 0) s = s.Substring(0, amp); }
        var sb = new StringBuilder();
        foreach (char c in s) if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
        return sb.ToString();
    }

    static bool AskRoleWindow(string admin, string hash, bool needRoom, out string role, out string room)
    {
        Application.EnableVisualStyles();
        var form = new Form();
        form.Text = AppName + " – pierwsze uruchomienie (wersja " + StarterVer + ")";
        form.FormBorderStyle = FormBorderStyle.FixedDialog;
        form.MaximizeBox = false; form.MinimizeBox = false;
        form.StartPosition = FormStartPosition.CenterScreen;
        form.Font = new Font("Segoe UI", 10f);
        form.ClientSize = new Size(440, needRoom ? 330 : 250);
        form.TopMost = true;
        try { form.Icon = Icon.ExtractAssociatedIcon(ExePath); } catch { }

        var title = new Label { Text = "Kim jesteś?", Font = new Font("Segoe UI", 14f, FontStyle.Bold), Left = 20, Top = 15, AutoSize = true };
        var rPlayer = new RadioButton { Text = "Gracz", Left = 24, Top = 60, Width = 380, Checked = true };
        var rAdmin = new RadioButton { Text = "Admin (" + admin + ") – wymaga hasła", Left = 24, Top = 90, Width = 380 };
        var lPass = new Label { Text = "Hasło admina:", Left = 44, Top = 125, AutoSize = true, Enabled = false };
        var tPass = new TextBox { Left = 150, Top = 122, Width = 260, UseSystemPasswordChar = true, Enabled = false };
        const string roomPlayer = "Link od admina (admin widzi go w oknie swojego programu):";
        const string roomAdmin = "Masz już pokój? Wklej swój stary link tablicy (puste = nowy):";
        var lRoom = new Label { Text = roomPlayer, Left = 20, Top = 170, AutoSize = true, Visible = needRoom };
        var tRoom = new TextBox { Left = 24, Top = 195, Width = 386, Visible = needRoom };
        var info = new Label { Left = 20, Top = needRoom ? 232 : 160, Width = 400, Height = 40, ForeColor = Color.DimGray,
            Text = "Wybór zapisuje się na tym komputerze. Program zapyta o to tylko raz." };
        var ok = new Button { Text = "Dalej", Left = 230, Top = form.ClientSize.Height - 50, Width = 85, Height = 32 };
        var cancel = new Button { Text = "Anuluj", Left = 325, Top = form.ClientSize.Height - 50, Width = 85, Height = 32, DialogResult = DialogResult.Cancel };
        EventHandler sync = (s, e) => { lPass.Enabled = tPass.Enabled = rAdmin.Checked; lRoom.Text = rAdmin.Checked ? roomAdmin : roomPlayer; if (rAdmin.Checked) tPass.Focus(); };
        rPlayer.CheckedChanged += sync; rAdmin.CheckedChanged += sync;

        string chosenRole = null, chosenRoom = null;
        ok.Click += (s, e) =>
        {
            if (rAdmin.Checked && !CheckPass(tPass.Text, hash))
            {
                MessageBox.Show(form, "Złe hasło admina. Jeśli jesteś zwykłym graczem, zaznacz „Gracz”.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                tPass.SelectAll(); tPass.Focus(); return;
            }
            string r = needRoom ? tRoom.Text.Trim() : null;
            if (needRoom && !rAdmin.Checked && CleanRoom(r) == "")
            {
                MessageBox.Show(form, "Wklej link od admina. Admin widzi go w oknie programu DSJ4 Live jako „Link dla kolegi do instalacji”.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                tRoom.Focus(); return;
            }
            chosenRole = rAdmin.Checked ? "admin" : "gracz"; chosenRoom = r;
            form.DialogResult = DialogResult.OK;
        };
        form.Controls.AddRange(new Control[] { title, rPlayer, rAdmin, lPass, tPass, lRoom, tRoom, info, ok, cancel });
        form.AcceptButton = ok; form.CancelButton = cancel;
        var res = form.ShowDialog();
        role = chosenRole; room = chosenRoom;
        return res == DialogResult.OK && role != null;
    }

    // ------------------------------------------------------------------ drobiazgi
    static Dictionary<string, object> ReadJson(string path)
    {
        try { if (File.Exists(path)) { var d = Json.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>; if (d != null) return d; } } catch { }
        return new Dictionary<string, object>();
    }
    static void WriteText(string path, string text) { File.WriteAllText(path, text, new UTF8Encoding(false)); }
    static string Utf8(this byte[] b) { return new UTF8Encoding(false).GetString(b).TrimStart('﻿'); }
    static string Str(Dictionary<string, object> d, string k, string def)
    {
        object v; if (d == null || !d.TryGetValue(k, out v) || v == null) return def;
        return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
    }
    static string Hex(byte[] h) { var sb = new StringBuilder(); foreach (var b in h) sb.Append(b.ToString("x2")); return sb.ToString(); }
    static string Short(Exception e) { var w = e as WebException; if (w != null && w.Response is HttpWebResponse) return "serwer: " + (int)((HttpWebResponse)w.Response).StatusCode; return e.Message; }
    static string Ascii(string s)
    {
        string a = "ąćęłńóśźżĄĆĘŁŃÓŚŹŻ„”–", b = "acelnoszzACELNOSZZ\"\"-";
        var sb = new StringBuilder();
        foreach (char c in s) { int i = a.IndexOf(c); sb.Append(i >= 0 ? b[i] : c); }
        return sb.ToString();
    }
    static string JoinArgs(string[] a)
    {
        var sb = new StringBuilder();
        foreach (var s in a) { if (sb.Length > 0) sb.Append(' '); sb.Append(s.IndexOf(' ') >= 0 || s == "" ? "\"" + s + "\"" : s); }
        return sb.ToString();
    }
    static void Line(string s, ConsoleColor c)
    {
        if (Gui != null)
        {
            Color col = c == ConsoleColor.Green ? Color.FromArgb(110, 220, 140) : c == ConsoleColor.Yellow ? Color.FromArgb(255, 190, 90) : c == ConsoleColor.Red ? Color.FromArgb(255, 120, 120) : c == ConsoleColor.Cyan ? Color.FromArgb(120, 190, 255) : Color.Gainsboro;
            Gui.AddLog(s, col);
            return;
        }
        try { Console.ForegroundColor = c; } catch { }
        Console.WriteLine(s);
        try { Console.ResetColor(); } catch { }
    }
    static void Fail(string s)
    {
        Line(" " + s, ConsoleColor.Red);
        if (Gui != null) { try { Gui.Invoke((Action)(() => MessageBox.Show(Gui, s, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning))); } catch { } return; }
        Pause();
    }
    static void Pause()
    {
        if (Gui != null) return;
        Console.WriteLine();
        Console.Write(" Nacisnij Enter, zeby zamknac to okno.");
        try { Console.ReadLine(); } catch { }
    }
}
