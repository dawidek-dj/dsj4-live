// DSJ4 Live - starter (DSJ4-Live.exe)
// Zastepuje START.bat: przy kazdym uruchomieniu sprawdza na GitHubie, czy jest nowa wersja programu,
// sam ja instaluje, a potem uruchamia program\DSJ4-Live.ps1 w tym samym oknie.
// Za pierwszym razem pyta, kim jest gracz (gracz albo admin z haslem).
//
// Kompilacja (Linux/mono albo Windows):
//   mcs -sdk:4.5 -target:exe -out:DSJ4-Live.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll DSJ4-Live-starter.cs
//
// Napisy w konsoli bez polskich znakow (stara czcionka konsoli psuje ogonki), w okienku z ogonkami.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("DSJ4 Live")]
[assembly: AssemblyProduct("DSJ4 Live")]
[assembly: AssemblyDescription("Wyniki na zywo z Deluxe Ski Jump 4")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Starter
{
    const string StarterVer = "13.12.2026-1";
    const string Repo = "dawidek-dj/dsj4-live";
    const string DefaultAdmin = "Dawid";
    const string DefaultPassHash = "66e016e1b41af0b0a5cb227b75dbe8d64bf43d5aa9b8c39650f6149f6a93b5e1";
    const string PassSalt = "dsj4live|";

    static string Dir;           // folder instalacji (tam, gdzie lezy exe)
    static string ExePath;
    static string Branch = "main";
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
        try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }   // TLS 1.2
        try { Console.Title = "DSJ4 Live"; } catch { }
        ExePath = Assembly.GetExecutingAssembly().Location;
        Dir = Path.GetDirectoryName(ExePath);

        bool skipUpdate = false, afterSelf = false, consoleOnly = false;
        var pass = new List<string>();
        foreach (var a in args)
        {
            if (a == "--bez-aktualizacji") skipUpdate = true;
            else if (a == "--po-aktualizacji") afterSelf = true;
            else if (a == "--konsola") consoleOnly = true;
            else if (a.StartsWith("--galaz=")) Branch = a.Substring(8);
            else pass.Add(a);
        }

        try { foreach (var f in Directory.GetFiles(Dir, "*.old")) { try { File.Delete(f); } catch { } } } catch { }

        Line("==============================================================", ConsoleColor.Cyan);
        Line(" DSJ4 Live - starter " + StarterVer, ConsoleColor.Cyan);
        Line("==============================================================", ConsoleColor.Cyan);

        // exe lezy luzem np. na Pulpicie: instalujemy do osobnego folderu DSJ4-Live obok
        if (!Directory.Exists(Path.Combine(Dir, "program")) && Directory.GetFileSystemEntries(Dir).Length > 4)
        {
            string target = Path.Combine(Dir, "DSJ4-Live");
            Directory.CreateDirectory(target);
            string newExe = Path.Combine(target, "DSJ4-Live.exe");
            File.Copy(ExePath, newExe, true);
            Line(" Instaluje w folderze: " + target, ConsoleColor.White);
            Process.Start(new ProcessStartInfo(newExe, JoinArgs(args)) { UseShellExecute = false, WorkingDirectory = target });
            return 0;
        }

        // 1. co jest nowego na GitHubie
        Dictionary<string, object> manifest = null;
        Dictionary<string, string> tree = null;
        string commit = null;
        if (!skipUpdate)
        {
            Console.Write(" Sprawdzam aktualizacje... ");
            try
            {
                using (var wc = new Net())
                {
                    wc.Headers["Accept"] = "application/vnd.github.sha";
                    commit = wc.DownloadString("https://api.github.com/repos/" + Repo + "/commits/" + Branch).Trim();
                }
                if (commit.Length != 40) throw new Exception("zla odpowiedz GitHuba");
                manifest = Json.DeserializeObject(Download("aktualizacja/wersja.json", commit, null).Utf8()) as Dictionary<string, object>;
                tree = GetTree(commit);
                Line("OK", ConsoleColor.Green);
            }
            catch (Exception e)
            {
                Line("nie udalo sie (" + Short(e) + ").", ConsoleColor.Yellow);
                Line(" Uruchamiam wersje, ktora jest na tym komputerze.", ConsoleColor.Yellow);
                manifest = null; tree = null;
            }
        }

        string admin = Str(manifest, "admin", DefaultAdmin);
        string passHash = Str(manifest, "haslo_admina_sha256", DefaultPassHash);

        // 2. pierwsze uruchomienie: kim jestes
        string instPath = Path.Combine(Dir, "program", "instalacja.json");
        string cfgPath = Path.Combine(Dir, "program", "ustawienia.json");
        var inst = ReadJson(instPath);
        string role = Str(inst, "rola", "");
        if (role != "admin" && role != "gracz")
        {
            string room = null;
            bool needRoom = !File.Exists(cfgPath);
            if (needRoom && manifest == null)
            {
                Fail("Pierwsza instalacja wymaga internetu. Sprawdz polaczenie i uruchom DSJ4-Live.exe jeszcze raz.");
                return 1;
            }
            if (!AskRole(admin, passHash, needRoom, consoleOnly, out role, out room)) { Line(" Anulowano.", ConsoleColor.Yellow); return 1; }
            Directory.CreateDirectory(Path.Combine(Dir, "program"));
            if (needRoom)
            {
                var cfg = new Dictionary<string, object>();
                cfg["pokoj"] = room; cfg["serwer"] = "https://ntfy.sh"; cfg["nick"] = ""; cfg["skoczek"] = "";
                cfg["folder_stats"] = ""; cfg["admin"] = role == "admin" ? "" : admin; cfg["token"] = "";
                WriteText(cfgPath, Json.Serialize(cfg));
            }
            inst["rola"] = role;
            WriteText(instPath, Json.Serialize(inst));
            Line(role == "admin" ? " Zapisano: ten komputer to ADMIN." : " Zapisano: ten komputer to GRACZ (admin: " + admin + ").", ConsoleColor.Green);
        }
        ApplyRole(cfgPath, role, admin);

        // 3. aktualizacja plikow
        if (manifest != null && tree != null)
        {
            try
            {
                int r = Update(manifest, tree, commit, role, afterSelf, args);
                if (r == 2) return 0;      // exe sie podmienil i uruchomil od nowa
                string ver = Str(manifest, "wersja", "");
                if (ver != "" && Str(inst, "wersja", "") != ver) { inst["wersja"] = ver; inst["rola"] = role; WriteText(instPath, Json.Serialize(inst)); }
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
            using (var p = Process.Start(psi)) { p.WaitForExit(); code = p.ExitCode; }
        }
        catch (Exception e) { Line(" Nie udalo sie uruchomic PowerShella: " + Short(e), ConsoleColor.Red); }
        Pause();
        return code;
    }

    // ------------------------------------------------------------------ aktualizacja
    static int Update(Dictionary<string, object> manifest, Dictionary<string, string> tree, string commit, string role, bool afterSelf, string[] args)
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
            bool isExe = Str(f, "exe", "") == "True" || Str(f, "exe", "") == "true";
            string local = isExe ? ExePath : Path.Combine(Dir, dst.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(local))
            {
                if (Str(f, "tylko_gdy_brak", "").ToLowerInvariant() == "true") continue;   // np. douczone wzorce wiatru
                if (BlobSha(File.ReadAllBytes(local)) == tree[src]) continue;
            }
            f["_local"] = local;
            if (isExe) { if (!afterSelf) exeEntry = f; } else todo.Add(f);
        }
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
            byte[] data = Download(Str(exeEntry, "zrodlo", ""), commit, tree);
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
                byte[] data = Download(Str(f, "zrodlo", ""), commit, tree);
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

    static byte[] Download(string src, string commit, Dictionary<string, string> tree)
    {
        string url = "https://raw.githubusercontent.com/" + Repo + "/" + commit + "/" + src;
        byte[] data;
        using (var wc = new Net()) data = wc.DownloadData(url);
        if (tree != null && tree.ContainsKey(src) && BlobSha(data) != tree[src]) throw new Exception("plik pobral sie niepelny");
        return data;
    }

    static Dictionary<string, string> GetTree(string commit)
    {
        string s;
        using (var wc = new Net()) s = wc.DownloadString("https://api.github.com/repos/" + Repo + "/git/trees/" + commit + "?recursive=1");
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

    static bool CheckPass(string pass, string hash)
    {
        using (var sha = SHA256.Create())
            return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(PassSalt + pass.Trim()))) == hash.ToLowerInvariant();
    }

    static bool AskRole(string admin, string hash, bool needRoom, bool consoleOnly, out string role, out string room)
    {
        if (!consoleOnly)
        {
            try { return AskRoleWindow(admin, hash, needRoom, out role, out room); }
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
        if (needRoom)
        {
            while (string.IsNullOrEmpty(room))
            {
                Console.Write(" Kod pokoju (z linku tablicy, np. dsj4-1a2b3c4d): ");
                string r = Console.ReadLine();
                if (r == null) return false;
                room = CleanRoom(r);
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
        form.Text = "DSJ4 Live – pierwsze uruchomienie";
        form.FormBorderStyle = FormBorderStyle.FixedDialog;
        form.MaximizeBox = false; form.MinimizeBox = false;
        form.StartPosition = FormStartPosition.CenterScreen;
        form.Font = new Font("Segoe UI", 10f);
        form.ClientSize = new Size(440, needRoom ? 330 : 250);
        form.TopMost = true;

        var title = new Label { Text = "Kim jesteś?", Font = new Font("Segoe UI", 14f, FontStyle.Bold), Left = 20, Top = 15, AutoSize = true };
        var rPlayer = new RadioButton { Text = "Gracz", Left = 24, Top = 60, Width = 380, Checked = true };
        var rAdmin = new RadioButton { Text = "Admin (" + admin + ") – wymaga hasła", Left = 24, Top = 90, Width = 380 };
        var lPass = new Label { Text = "Hasło admina:", Left = 44, Top = 125, AutoSize = true, Enabled = false };
        var tPass = new TextBox { Left = 150, Top = 122, Width = 260, UseSystemPasswordChar = true, Enabled = false };
        var lRoom = new Label { Text = "Kod pokoju (z linku tablicy, np. dsj4-1a2b3c4d):", Left = 20, Top = 170, AutoSize = true, Visible = needRoom };
        var tRoom = new TextBox { Left = 24, Top = 195, Width = 386, Visible = needRoom };
        var info = new Label { Left = 20, Top = needRoom ? 232 : 160, Width = 400, Height = 40, ForeColor = Color.DimGray,
            Text = "Wybór zapisuje się na tym komputerze. Program zapyta o to tylko raz." };
        var ok = new Button { Text = "Dalej", Left = 230, Top = form.ClientSize.Height - 50, Width = 85, Height = 32 };
        var cancel = new Button { Text = "Anuluj", Left = 325, Top = form.ClientSize.Height - 50, Width = 85, Height = 32, DialogResult = DialogResult.Cancel };
        EventHandler sync = (s, e) => { lPass.Enabled = tPass.Enabled = rAdmin.Checked; if (rAdmin.Checked) tPass.Focus(); };
        rPlayer.CheckedChanged += sync; rAdmin.CheckedChanged += sync;

        string chosenRole = null, chosenRoom = null;
        ok.Click += (s, e) =>
        {
            if (rAdmin.Checked && !CheckPass(tPass.Text, hash))
            {
                MessageBox.Show(form, "Złe hasło admina. Jeśli jesteś zwykłym graczem, zaznacz „Gracz”.", "DSJ4 Live", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                tPass.SelectAll(); tPass.Focus(); return;
            }
            string r = needRoom ? CleanRoom(tRoom.Text) : null;
            if (needRoom && r == "")
            {
                MessageBox.Show(form, "Wpisz kod pokoju. Znajdziesz go w linku do tablicy, po „pokoj=”.", "DSJ4 Live", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
        try { Console.ForegroundColor = c; } catch { }
        Console.WriteLine(s);
        try { Console.ResetColor(); } catch { }
    }
    static void Fail(string s) { Line(" " + s, ConsoleColor.Red); Pause(); }
    static void Pause()
    {
        Console.WriteLine();
        Console.Write(" Nacisnij Enter, zeby zamknac to okno.");
        try { Console.ReadLine(); } catch { }
    }
}
