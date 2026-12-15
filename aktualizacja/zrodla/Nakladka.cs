// Nakladka na ekran gry: przezroczyste okno zawsze na wierzchu, ktorego nie da sie kliknac (mysz przechodzi do gry).
// Nic nie wstrzykuje do gry i niczego w niej nie zmienia. Pokazuje:
//  - na belce i w locie: "DO POBICIA: 187.5 m" (ile trzeba skoczyc, zeby wyprzedzic rywala w tej czesci konkursu),
//  - po skoku rywala: krotki komunikat z jego wynikiem,
//  - na belce, po wlasnym skoku i na ekranie wynikow: tabelke "Ty vs rywal" z biezacego konkursu,
//  - w trakcie konkursu maly pasek u gory: czy rywal juz skoczyl w tej serii (na belce / w locie / wynik),
//  - po wlasnym skoku i po eksporcie statystyk: u gory "Zapisano na tablicy" (bez patrzenia w telefon).
// Dane: te same wiadomosci, ktore dostaje tablica (pokoj ntfy, jedno polaczenie strumieniowe),
// i stan wlasnego skoczka z programu (linie @@STAN). Liczenie jak na tablicy (index.html: build, analyze, toBeat, needDist).
// Okno rysuje sie tylko przy zmianie tresci (UpdateLayeredWindow), bez petli i bez timera co klatke.
// Zrzuty ekranu programu (odczyt cyfr, powtorki) nie widza nakladki: okno warstwowe nie trafia do BitBlt bez CAPTUREBLT,
// a od Windows 10 2004 okno jest dodatkowo wylaczone z przechwytywania (WDA_EXCLUDEFROMCAPTURE).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class Nakladka
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    readonly OknoGlowne gui;
    readonly string me, server, room, token;
    readonly bool optBeat, optRival, optPill, optNote, qMine;
    readonly string optTable;            // "pelna", "zwinieta", "wylaczona"
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly Model model = new Model();
    OverlayWindow win, pill;
    // pasek rywala: widoczny w trakcie konkursu, gdy gra jest na wierzchu
    DateTime gameAt = DateTime.MinValue; bool inMenu; int gamePid; string pillSig = "";
    readonly System.Windows.Forms.Timer fgTimer = new System.Windows.Forms.Timer { Interval = 2000 };
    int scrW = 1920, scrH = 1080;
    float sc = 1f;

    // stan wlasnego skoczka (z programu)
    Dictionary<string, object> cond; bool condRun; DateTime condAt;
    DateTime tableUntil = DateTime.MinValue;    // tabelka po wlasnym skoku
    bool resultsScreen;
    string toastBig, toastSub; DateTime toastUntil = DateTime.MinValue;
    // "zapisano na tablicy" u gory ekranu (w pasku rywala albo sam)
    string noteTxt, noteDet = ""; Color noteCol; DateTime noteUntil = DateTime.MinValue;
    readonly System.Windows.Forms.Timer noteTimer = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    string lastSig = "", lastLogged = "";

    // pomiar obciazenia
    readonly Stopwatch work = new Stopwatch();     // watek okna: dane, liczenie, rysowanie
    long netTicks;                                  // watek sieci: czytanie wiadomosci (Stopwatch ticks)
    int renders; double renderMax, renderSum;
    DateTime repAt; TimeSpan procAt; long workAt, netAt; int rendersAt;
    bool off, warnedFs;

    // na kogo czeka blokada "rywal" po koncowych wynikach konkursu: { id konkursu, nick, co robi } albo null
    // (ustawiane przez nakladke, bo tylko ona zna stan tablicy; bez nakladki blokada nie czeka)
    public static Func<string[]> RivalWait;

    public static void Start(OknoGlowne gui, Dictionary<string, object> cfg)
    {
        try { new Nakladka(gui, cfg).Init(); }
        catch (Exception e) { gui.AddLog(Time() + "  !!  Nakładka nie wystartowała: " + e.Message, Color.FromArgb(255, 190, 90)); }
    }

    Nakladka(OknoGlowne gui, Dictionary<string, object> cfg)
    {
        this.gui = gui;
        me = Str(cfg, "nick"); server = Str(cfg, "serwer"); if (server == "") server = "https://ntfy.sh";
        room = Str(cfg, "pokoj"); token = Str(cfg, "token");
        optBeat = Str(cfg, "nakladka").ToLowerInvariant() != "false";
        optRival = Str(cfg, "nakladka_rywal").ToLowerInvariant() != "false";
        optPill = Str(cfg, "nakladka_pasek").ToLowerInvariant() != "false";
        optNote = Str(cfg, "nakladka_zapis").ToLowerInvariant() != "false";
        optTable = Str(cfg, "nakladka_tabela"); if (optTable != "zwinieta" && optTable != "wylaczona") optTable = "pelna";
        qMine = Str(cfg, "kwalifikacje").ToLowerInvariant() != "false";
        model.admin = Str(cfg, "admin"); model.meNick = me; model.meQ = qMine;
    }

    void Init()
    {
        if (me == "" || room == "") return;
        IntPtr old = DpiOn();
        try
        {
            win = new OverlayWindow();
            var h = win.Handle;     // okno tworzone jako swiadome DPI: piksele 1:1 z ekranem gry
            scrW = GetSystemMetrics(0); scrH = GetSystemMetrics(1);
            try { SetWindowDisplayAffinity(h, 0x11); } catch { }   // WDA_EXCLUDEFROMCAPTURE (Windows 10 2004+)
            pill = new OverlayWindow();
            try { SetWindowDisplayAffinity(pill.Handle, 0x11); } catch { }
        }
        finally { DpiOff(old); }
        sc = Math.Max(0.6f, scrH / 1080f);
        timer.Tick += (s, e) => { timer.Stop(); Refresh(); };
        fgTimer.Tick += (s, e) => { work.Start(); try { RefreshPill(); } catch { } finally { work.Stop(); } };
        noteTimer.Tick += (s, e) =>
        {
            noteTimer.Stop(); work.Start();
            try
            {
                RefreshPill();
                var now = DateTime.Now; var nx = DateTime.MaxValue;
                if (noteUntil > now) nx = noteUntil; if (toastUntil > now && toastUntil < nx) nx = toastUntil;
                if (nx != DateTime.MaxValue) { noteTimer.Interval = Math.Max(50, (int)(nx - now).TotalMilliseconds + 50); noteTimer.Start(); }
            }
            catch { }
            finally { work.Stop(); }
        };
        gui.Stan += OnLocal;
        RivalWait = WaitingFor;
        gui.FormClosed += (s, e) => { try { win.Dispose(); pill.Dispose(); } catch { } };
        repAt = DateTime.Now; procAt = Process.GetCurrentProcess().TotalProcessorTime;
        var rep = new System.Windows.Forms.Timer { Interval = 5 * 60 * 1000 };
        rep.Tick += (s, e) => Report(false);
        rep.Start();
        var th = new Thread(NetLoop) { IsBackground = true, Name = "nakladka-ntfy", Priority = ThreadPriority.BelowNormal };
        th.Start();
        var parts = new List<string>();
        if (optBeat) parts.Add("„do pobicia” na belce i w locie");
        if (optRival) parts.Add("komunikat po skoku rywala");
        if (optPill) parts.Add("pasek rywala u góry");
        if (optNote) parts.Add("„zapisano na tablicy” po skoku");
        if (optTable != "wylaczona") parts.Add("tabelka z rywalem (" + (optTable == "pelna" ? "pełna" : "zwinięta") + ")");
        Log("Nakładka na ekran gry włączona: " + string.Join(", ", parts.ToArray()) + ". Obciążenie wypiszę tu co 5 minut gry.", true);
    }

    // ------------------------------------------------------------------ dane z pokoju (watek w tle)
    void NetLoop()
    {
        string since = "all"; int fails = 0;
        while (!off && !gui.IsDisposed)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(server.TrimEnd('/') + "/" + Uri.EscapeDataString(room) + "/json?since=" + since);
                if (token != "") req.Headers["Authorization"] = "Bearer " + token;
                req.Timeout = 20000; req.ReadWriteTimeout = 150000; req.UserAgent = "DSJ4-Live";
                using (var resp = req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    fails = 0; string line;
                    while ((line = rd.ReadLine()) != null)
                    {
                        long t0 = Stopwatch.GetTimestamp();
                        var d = Parse(line, ref since);
                        Interlocked.Add(ref netTicks, Stopwatch.GetTimestamp() - t0);
                        if (d == null) continue;
                        try { gui.BeginInvoke((Action)(() => OnRemote(d))); } catch { return; }
                    }
                }
            }
            catch { }
            fails++;
            Thread.Sleep(Math.Min(60000, 3000 * fails));
        }
    }

    Dictionary<string, object> Parse(string line, ref string since)
    {
        if (line.IndexOf("\"message\"", StringComparison.Ordinal) < 0) return null;
        Dictionary<string, object> o;
        try { o = json.DeserializeObject(line) as Dictionary<string, object>; } catch { return null; }
        if (o == null || Str(o, "event") != "message") return null;
        if (Str(o, "id") != "") since = Str(o, "id");
        if (Str(o, "title").StartsWith("dsj4img")) return null;
        Dictionary<string, object> m;
        try { m = json.DeserializeObject(Str(o, "message")) as Dictionary<string, object>; } catch { return null; }
        if (m == null) return null;
        double tm = Num(o, "time") ?? 0;
        m["_live"] = tm > 0 && tm >= UnixNow() - 90;
        return m;
    }

    void OnRemote(Dictionary<string, object> d)
    {
        if (off) return;
        work.Start();
        try
        {
            bool live = d.ContainsKey("_live") && (bool)d["_live"];
            var ev = model.Add(d, live);
            if (!live) return;
            if (ev != null && !ev.res && ev.nick != me && optRival) RivalToast(ev);
            // kolega wlaczyl program: napis u gory ekranu gry
            string nk = Str(d, "nick");
            if (Str(d, "t") == "hello" && nk != "" && nk != me && (optNote || optPill)) Info(nk + " dołączył do sesji (program włączony)", PillDone, 8);
            Refresh();
            RefreshPill();
        }
        catch { }
        finally { work.Stop(); }
    }

    // stan z programu na tym komputerze (linie @@STAN)
    void OnLocal(Dictionary<string, object> d)
    {
        if (off) return;
        work.Start();
        try
        {
            string t = Str(d, "t");
            // pierwszy odczyt ekranu gry po starcie: kto jeszcze jest w sesji
            if (!sessionShown && (t == "state" || t == "hill" || t == "run") && (optNote || optPill)) { sessionShown = true; SessionInfo(); }
            if (t == "state")
            {
                string st = Str(d, "st");
                if (st == "belka")
                {
                    var x = d.ContainsKey("x") ? d["x"] as Dictionary<string, object> : null;
                    var c = new Dictionary<string, object>();
                    if (x != null) foreach (var kv in x) c[kv.Key] = kv.Value;
                    c["hill"] = Str(d, "hill");
                    cond = c; condRun = false; condAt = DateTime.Now; tableUntil = DateTime.MinValue;
                    InGame(true);
                }
                else if (st == "wyniki") { resultsScreen = Str(d, "on").ToLowerInvariant() == "true"; if (resultsScreen) InGame(false); }
                else if (st == "zawody") { cond = null; InGame(true); }     // w zawodach, skacza inni: pasek rywala juz widac
                else { cond = null; if (st == "menu") { tableUntil = DateTime.MinValue; inMenu = true; } }
            }
            else if (t == "run") { cond = d; condRun = true; condAt = DateTime.Now; InGame(true); }
            else if (t == "jump") { cond = null; tableUntil = DateTime.Now.AddSeconds(12); InGame(false); }
            else if (t == "hill") { cond = null; inMenu = true; }
            else if (t == "zapis") { if (optNote) Note(d); return; }
            else return;
            Refresh();
            RefreshPill();
        }
        catch { }
        finally { work.Stop(); }
    }

    bool sessionShown;
    void SessionInfo()
    {
        var on = new List<string>();
        foreach (var n in model.Recent(me, 20))
        {
            string live = model.LiveState(n);
            int ago = model.SeenAgoMin(n);
            on.Add(n + (live == "belka" ? " (na belce)" : live == "lot" ? " (skacze)" : live == "zawody" ? " (w zawodach)" : ago <= 1 ? " (aktywny teraz)" : " (aktywny " + ago + " min temu)"));
        }
        if (on.Count > 0) Info("W sesji: " + string.Join(", ", on.ToArray()), PillDone, 8);
        else
        {
            var old = model.Connected(me).ToList();
            Info(old.Count > 0 ? "Kolega nie jest teraz w sesji (" + string.Join(", ", old.Select(n => n + ": ostatnio " + model.SeenAgoMin(n) + " min temu").ToArray()) + "). Pokażę, gdy dołączy."
                : "Na razie jesteś w sesji sam. Pokażę, gdy kolega dołączy.", PillWait, 8);
        }
    }
    // krotki napis u gory ekranu gry (to samo miejsce co "Zapisano na tablicy")
    void Info(string txt, Color col, double sec)
    {
        noteTxt = txt; noteDet = ""; noteCol = col;
        noteUntil = DateTime.Now.AddSeconds(sec);
        noteTimer.Stop(); noteTimer.Interval = (int)(noteUntil - DateTime.Now).TotalMilliseconds + 50; noteTimer.Start();
        Log("Nakładka: " + txt, true);
        RefreshPill();
    }

    // gra jest na wierzchu, gdy skoczek siedzi na belce: zapamietujemy jej proces (pasek chowa sie po Alt+Tab)
    void InGame(bool learnPid)
    {
        gameAt = DateTime.Now; inMenu = false;
        if (learnPid) { try { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); if (pid != 0 && pid != (uint)Process.GetCurrentProcess().Id) gamePid = (int)pid; } catch { } }
    }
    bool GameOnTop()
    {
        if (gamePid == 0) return true;
        try { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return (int)pid == gamePid; } catch { return true; }
    }

    // pasek rywala u gory ekranu: w trakcie konkursu (od wejscia na belke do wyjscia do menu, najwyzej 15 min bez skoku)
    void RefreshPill()
    {
        if (off || pill == null) return;
        bool active = optPill && !inMenu && (DateTime.Now - gameAt).TotalMinutes < 15;
        if (active) { if (!fgTimer.Enabled) fgTimer.Start(); } else fgTimer.Stop();
        bool top = GameOnTop();
        var lines = active && top ? PillLines() : new List<KeyValuePair<Color, string>>();
        var head = new List<KeyValuePair<Color, string>>();
        if (DateTime.Now < noteUntil && top)
        {
            head.Add(new KeyValuePair<Color, string>(noteCol, noteTxt));
            if (noteDet != "") head.Add(new KeyValuePair<Color, string>(Color.Empty, noteDet));
            // bez paska rywala: pod napisem i tak stan rywala w tej serii (skoczył / jeszcze nie, kto prowadzi)
            if (!(active && top)) try { head.AddRange(PillLines()); } catch { }
        }
        // skok rywala: u gory ekranu, gdziekolwiek jestes w grze (takze w menu i na ekranie wynikow)
        if (DateTime.Now < toastUntil && top && optRival)
        {
            head.Add(new KeyValuePair<Color, string>(PillLive, "SKOCZYŁ " + toastBig));
            foreach (var ln in (toastSub ?? "").Split('\n')) if (ln.Trim() != "") head.Add(new KeyValuePair<Color, string>(Color.Empty, ln));
        }
        lines.InsertRange(0, head);
        string sig = string.Join("¦", lines.Select(l => (l.Key.IsEmpty ? "-" : l.Key.ToArgb().ToString()) + l.Value).ToArray());
        if (sig == pillSig) return;
        pillSig = sig;
        if (lines.Count == 0) { if (pill.Visible) pill.Hide(); return; }
        var sw = Stopwatch.StartNew();
        using (var bmp = ComposePill(lines, sc))
        {
            IntPtr old = DpiOn();
            try { pill.SetBitmap(bmp, (scrW - bmp.Width) / 2, (int)(12 * sc)); } finally { DpiOff(old); }
        }
        sw.Stop();
        double ms = sw.Elapsed.TotalMilliseconds; renders++; renderSum += ms; if (ms > renderMax) renderMax = ms;
    }

    static readonly Color PillWait = Color.FromArgb(170, 180, 200), PillLive = Color.FromArgb(255, 176, 32), PillDone = Color.FromArgb(40, 200, 90);
    static readonly Color NoteOk = Color.FromArgb(60, 220, 110), NoteBad = Color.FromArgb(240, 80, 70);

    // program wyslal skok albo wyniki z eksportu na tablice (albo wysylka sie nie udala): 6 s u gory ekranu gry
    void Note(Dictionary<string, object> d)
    {
        bool ok = Str(d, "ok").ToLowerInvariant() == "true";
        string co = Str(d, "co");
        string txt; noteDet = "";
        if (co == "skok")
        {
            // belka (zmiana trenera / jury) i punkty za belke i wiatr: tak samo jak przy skoku rywala
            Func<string, int?> I = k => { var x = Num(d, k); return x.HasValue ? (int?)(int)x.Value : null; };
            var ev = new Ev { gate = I("gate"), gateStart = I("gate_start"), gateJury = I("gate_jury"), juryD = I("gate_jury_d"), gatePts = Num(d, "gate_pts"), windPts = Num(d, "wind_pts"), windMs = Num(d, "wind_ms"), windDir = Str(d, "wind_dir") };
            if (ok) noteDet = Model.Detail(ev);
            double? dist = Num(d, "dist"), total = Num(d, "total"); var pl = Num(d, "place");
            string det = dist.HasValue ? dist.Value.ToString("0.0#", Inv) + " m" : "";
            if (ok && total.HasValue) det += " · " + F1(total.Value) + " pkt";
            if (ok && pl.HasValue) det += " · " + (int)pl.Value + ". miejsce";
            txt = ok ? ("Zapisano na tablicy: skok " + det).Trim() : "Skok NIE został wysłany na tablicę" + (det != "" ? " (" + det + ")" : "") + " · szczegóły w Dzienniku";
        }
        else
        {
            string kind = Str(d, "kind"); var se = Num(d, "series");
            string what = kind == "qual" ? "Wyniki kwalifikacji" : Str(d, "final").ToLowerInvariant() == "true" ? "Wyniki końcowe konkursu" : se.HasValue && se.Value >= 1 ? "Wyniki " + (int)se.Value + ". serii" : "Wyniki";
            txt = ok ? "Zapisano na tablicy: " + what.ToLowerInvariant() + " (eksport statystyk)" : what + " NIE zostały wysłane na tablicę · szczegóły w Dzienniku";
        }
        noteTxt = txt; noteCol = ok ? NoteOk : NoteBad;
        noteUntil = DateTime.Now.AddSeconds(ok ? 8 : 10);
        noteTimer.Stop(); noteTimer.Interval = (int)(noteUntil - DateTime.Now).TotalMilliseconds + 50; noteTimer.Start();
        Log("Nakładka: " + txt + (noteDet != "" ? " (" + noteDet + ")" : ""), ok);
        RefreshPill();
    }
    // Czy kolega z tej sesji nie ma jeszcze na tablicy koncowych wynikow mojego ostatniego konkursu?
    // Czekamy tylko na gracza, ktory cos wyslal w ostatnich 20 min (wyszedl z gry = nie czekamy).
    // Koniec konkursu kolegi = jego eksport koncowych wynikow (z miejscem i awansem) albo juz kolejny konkurs.
    string[] WaitingFor()
    {
        try
        {
            Comp c = model.LatestComp(me);
            if (c == null) return null;
            foreach (var n in model.Recent(me, 20))
            {
                Player rp; c.players.TryGetValue(n, out rp);
                if (rp != null && rp.P.done) continue;
                string live = model.LiveState(n), what;
                if (live == "belka") what = "siedzi na belce";
                else if (live == "lot") what = "skacze";
                else
                {
                    int k = rp == null ? 0 : rp.v.jmp.Count;
                    if (k == 0) what = live == "zawody" ? "jeszcze nie skakał w tym konkursie" : "jeszcze nie zaczął tego konkursu";
                    else what = "oddał " + k + (k == 1 ? " skok" : k < 5 ? " skoki" : " skoków") + ", czekam na jego wyniki końcowe";
                }
                return new[] { c.id ?? c.key ?? "", n, what };
            }
        }
        catch { }
        return null;
    }

    List<KeyValuePair<Color, string>> PillLines()
    {
        var res = new List<KeyValuePair<Color, string>>();
        Comp c = cond != null ? model.CurrentComp(me, cond, qMine) : model.LatestComp(me);
        if (c == null) return res;
        Player mp; c.players.TryGetValue(me, out mp);
        var P = mp != null ? mp.P : new Analysis();
        bool qOn = mp != null && mp.v.qOn.HasValue ? mp.v.qOn.Value : qMine;
        int s;
        if (cond != null || (P.max == 0 && P.qual == null)) s = P.max > 0 ? P.max + 1 : (P.qual == null && qOn ? 0 : 1);
        else s = P.max > 0 ? P.max : 0;     // po skoku: ta czesc konkursu, ktora wlasnie skoczylem
        Seg mine = s == 0 ? P.qual : (P.s.ContainsKey(s) ? P.s[s] : null);
        string stage = Stage(s);
        foreach (var n in model.Connected(me))
        {
            Player rp; c.players.TryGetValue(n, out rp);
            Seg a = rp == null ? null : (s == 0 ? rp.P.qual : (rp.P.s.ContainsKey(s) ? rp.P.s[s] : null));
            string live = model.LiveState(n);
            if (live == "belka" || live == "lot")
            {
                // rywal skacze teraz: jego nastepna czesc konkursu (moze byc inna niz moja)
                int rs = rp == null ? s : rp.P.max > 0 ? rp.P.max + 1 : rp.P.qual != null ? 1 : (rp.v.qOn ?? qOn) ? 0 : 1;
                res.Add(new KeyValuePair<Color, string>(PillLive, n + " · " + Stage(rs) + ": " + (live == "belka" ? "na belce" : "w locie")));
            }
            else if (a != null && (a.total.HasValue || a.d.HasValue))
            {
                var t = new List<string>();
                if (a.d.HasValue) t.Add(a.d.Value.ToString("0.0#", Inv) + " m");
                if (a.total.HasValue) t.Add(F1(a.total.Value) + " pkt");
                if (a.place.HasValue) t.Add(a.place.Value + ". miejsce");
                if (mine != null && mine.total.HasValue && a.total.HasValue)
                {
                    double d = mine.total.Value - a.total.Value;
                    t.Add(Math.Abs(d) < 0.05 ? "remis" : d > 0 ? "Ty +" + F1(d) : "Ty −" + F1(-d));
                }
                res.Add(new KeyValuePair<Color, string>(PillDone, n + " · " + stage + ": " + string.Join(" · ", t.ToArray())));
                string det = Model.Detail(a.ev);
                if (det != "") res.Add(new KeyValuePair<Color, string>(Color.Empty, det));
            }
            else if (rp != null && rp.P.done)
                res.Add(new KeyValuePair<Color, string>(PillWait, n + ": zakończył ten konkurs"));
            else if (model.SeenAgoMin(n) > 20)
                res.Add(new KeyValuePair<Color, string>(PillWait, n + ": nie ma go teraz w sesji (ostatnio " + model.SeenAgoMin(n) + " min temu)"));
            else
                res.Add(new KeyValuePair<Color, string>(PillWait, n + " · " + stage + ": jeszcze nie skakał" + (live == "zawody" ? " (już w zawodach)" : "")));
        }
        return res;
    }

    static Bitmap ComposePill(List<KeyValuePair<Color, string>> lines, float s)
    {
        using (var f = new Font("Segoe UI", 14f * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var fs = new Font("Segoe UI", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var measure = new Bitmap(1, 1))
        using (var mg = Graphics.FromImage(measure))
        {
            mg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float padX = 12 * s, padY = 5 * s, dot = 9 * s, lh = f.Height + 2 * s;
            float w = lines.Max(l => mg.MeasureString(l.Value, l.Key.IsEmpty ? fs : f).Width);
            float lhs = fs.Height + 1 * s;
            int W = (int)Math.Ceiling(w + 2 * padX + dot + 8 * s), H = (int)Math.Ceiling(lines.Sum(l => l.Key.IsEmpty ? lhs : lh) + 2 * padY);
            var bmp = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var bg = new SolidBrush(Color.FromArgb(205, 14, 28, 70)))
            using (var white = new SolidBrush(Color.White))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                using (var path = Round(new RectangleF(0, 0, W, H), Math.Min(H / 2f, 14 * s))) g.FillPath(bg, path);
                float y = padY;
                foreach (var l in lines)
                {
                    if (l.Key.IsEmpty)
                    {
                        using (var dim = new SolidBrush(Color.FromArgb(215, 225, 235, 255))) g.DrawString(l.Value, fs, dim, padX + dot + 6 * s, y - 1 * s);
                        y += lhs; continue;
                    }
                    using (var db = new SolidBrush(l.Key)) g.FillEllipse(db, padX, y + (lh - dot) / 2, dot, dot);
                    g.DrawString(l.Value, f, white, padX + dot + 6 * s, y);
                    y += lh;
                }
            }
            return bmp;
        }
    }

    // ------------------------------------------------------------------ tresc
    class Block { public Color accent; public string label, big, sub; public List<string[]> rows; public bool mid; }

    void Refresh()
    {
        if (off || win == null) return;
        bool was = work.IsRunning; work.Start();
        try
        {
            var now = DateTime.Now;
            if (cond != null && (now - condAt).TotalSeconds > (condRun ? 60 : 120)) cond = null;
            var blocks = new List<Block>();
            Comp cc = cond != null ? model.CurrentComp(me, cond, qMine) : null;
            if (cond != null && optBeat && cc != null)
            {
                var b = BeatBlock(cc);
                if (b != null) blocks.Add(b);
            }
            bool tableNow = optTable != "wylaczona" && (cond != null || now < tableUntil || resultsScreen);
            if (tableNow)
            {
                Comp tc = cc ?? model.LatestComp(me);
                var b = TableBlock(tc);
                if (b != null) blocks.Add(b);
            }
            // skok rywala: od 15.12.2026-5 u gory ekranu (RefreshPill), nie na srodku

            // nastepne sprawdzenie: koniec komunikatu, koniec tabelki po skoku, przeterminowany stan
            DateTime next = DateTime.MaxValue;
            if (now < toastUntil) next = toastUntil;
            if (now < tableUntil && tableUntil < next) next = tableUntil;
            if (cond != null) { var ce = condAt.AddSeconds(condRun ? 61 : 121); if (ce < next) next = ce; }
            timer.Stop();
            if (next != DateTime.MaxValue) { timer.Interval = Math.Max(50, (int)Math.Min(int.MaxValue, (next - now).TotalMilliseconds + 30)); timer.Start(); }

            string sig = string.Join("¦", blocks.Select(x => x.label + "|" + x.big + "|" + x.sub + "|" + (x.rows == null ? "" : string.Join(";", x.rows.Select(r => string.Join(",", r)).ToArray()))).ToArray());
            if (sig == lastSig) return;
            lastSig = sig;
            if (blocks.Count == 0) { if (win.Visible) win.Hide(); return; }
            var sw = Stopwatch.StartNew();
            Draw(blocks);
            sw.Stop();
            double ms = sw.Elapsed.TotalMilliseconds;
            renders++; renderSum += ms; if (ms > renderMax) renderMax = ms;
            var beat = blocks.FirstOrDefault(x => x.label.StartsWith("DO POBICIA") || x.label.StartsWith("PROWADZENIE"));
            if (beat != null)
            {
                string l = beat.label + ": " + beat.big + (beat.sub != "" ? " (" + beat.sub + ")" : "");
                if (l != lastLogged) { lastLogged = l; Log("Nakładka: " + l.Replace("DO POBICIA", "do pobicia") + ", rysowanie " + ms.ToString("0.0", Inv) + " ms", true); }
            }
            CheckFullscreen();
        }
        catch (Exception e) { Log("Nakładka: błąd rysowania (" + e.Message + ")", false); }
        finally { if (!was) work.Stop(); }
    }

    Block BeatBlock(Comp c)
    {
        var x = model.ToBeat(c, me);
        if (x == null) return null;
        string live = condRun ? "W LOCIE" : "NA BELCE";
        if (x.sure != null)
            return new Block { accent = Color.FromArgb(40, 200, 90), label = "PROWADZENIE PEWNE · " + x.stage.ToUpperInvariant(), big = x.sure + " skończył bez tej serii", sub = "" };
        var H = model.HillCalc(c.key, c.hill, cond);
        string big, sub = x.who + ": " + F1(x.T) + " pkt";
        if (H == null) big = "potrzebujesz " + F1(x.need) + " pkt";
        else
        {
            var nd = Model.NeedDist(x.need, H, cond);
            string dir = Str(cond, "wind_dir"); double? v = Num(cond, "wind_ms");
            double dist = dir == "tail" && nd.tail.HasValue ? nd.tail.Value : dir == "head" && nd.head.HasValue ? nd.head.Value : nd.zero;
            big = M(dist);
            if (v.HasValue && v.Value > 0)
            {
                if (dir == "tail" || dir == "head") sub += " · wiatr " + v.Value.ToString("0.0", Inv) + " m/s " + (dir == "tail" ? "w plecy" : "pod narty");
                else
                {
                    var alt = new List<string>();
                    if (nd.tail.HasValue) alt.Add("w plecy " + M(nd.tail.Value));
                    if (nd.head.HasValue) alt.Add("pod narty " + M(nd.head.Value));
                    sub += " · bez wiatru" + (alt.Count > 0 ? " (" + string.Join(", ", alt.ToArray()) + ")" : "");
                }
            }
            if (H.est) sub += " · szacunkowo";
        }
        return new Block { accent = Color.FromArgb(40, 200, 90), label = "DO POBICIA · " + x.stage.ToUpperInvariant() + " · " + live, big = big, sub = sub };
    }

    // tabelka Ty vs rywal z biezacego konkursu
    Block TableBlock(Comp c)
    {
        if (c == null || c.players.Count < 2) return null;
        var ps = c.players.Values.ToList();
        Func<Player, double> score = p => p.P.max > 0 ? (p.P.total ?? 0) : (p.P.qual != null ? (p.P.qual.total ?? 0) : -1);
        Func<Player, int> lvl = p => p.P.max > 0 ? p.P.max : (p.P.qual != null ? 0 : -1);
        ps.Sort((a, b) => lvl(b) != lvl(a) ? lvl(b) - lvl(a) : score(b).CompareTo(score(a)));
        var rows = new List<string[]>();
        var lead = ps[0];
        string label = "KONKURS · " + HillName(c.hill).ToUpperInvariant();
        if (optTable == "zwinieta")
        {
            var a = ps[0]; var b = ps[1];
            string txt;
            if (lvl(a) < 0) return null;
            if (lvl(b) == lvl(a)) { double d = score(a) - score(b); txt = Math.Abs(d) < 0.05 ? "remis: " + a.nick + " i " + b.nick + " po " + F1(score(a)) + " pkt" : a.nick + " +" + F1(d) + " pkt nad " + b.nick; }
            else txt = a.nick + " " + F1(score(a)) + " pkt (" + Stage(lvl(a)) + ") · " + b.nick + (lvl(b) < 0 ? " jeszcze nie skakał" : " " + F1(score(b)) + " pkt (" + Stage(lvl(b)) + ")");
            return new Block { accent = Color.FromArgb(90, 150, 255), label = label, big = null, sub = txt };
        }
        int rank = 0;
        bool same = ps.All(p => lvl(p) == lvl(lead));     // miejsca tylko, gdy wszyscy sa po tej samej czesci konkursu
        foreach (var p in ps)
        {
            rank++;
            int l = lvl(p);
            string pts = l < 0 ? "jeszcze nie skakał" : F1(score(p)) + " pkt";
            string stage = l < 0 ? "" : Stage(l);
            var a = l > 0 ? p.P.s[l] : p.P.qual;
            string plc = a != null && a.place.HasValue ? a.place.Value + ". w grze" : "";
            string diff = "";
            if (p != lead && l >= 0 && l == lvl(lead)) diff = "−" + F1(score(lead) - score(p));
            string det = a != null ? Model.Detail(a.ev) : "";
            string dist = a != null && a.d.HasValue ? a.d.Value.ToString("0.0#", Inv) + " m" : "";
            rows.Add(new[] { (same && l >= 0 ? rank + "." : "–"), p.nick + (p.nick == me ? " (Ty)" : ""), dist, pts, stage, plc, diff });
            if (det != "") rows.Add(new[] { det });
        }
        return new Block { accent = Color.FromArgb(90, 150, 255), label = label, rows = rows, sub = "" };
    }

    void RivalToast(Ev e)
    {
        var info = model.StageOf(e);
        string stage = info == null ? "" : Stage(info.stage);
        toastBig = e.nick + ": " + e.dist.ToString("0.0#", Inv) + " m" + (e.fall ? " (upadek)" : "");
        var sub = new List<string>();
        if (e.total.HasValue) sub.Add("nota " + F1(e.total.Value) + " pkt");
        if (stage != "") sub.Add(stage);
        if (e.place.HasValue) sub.Add(e.place.Value + ". miejsce");
        if (info != null)
        {
            var mine = model.MyAt(me, info.compId, info.stage);
            if (mine.HasValue && e.total.HasValue)
            {
                double d = mine.Value - e.total.Value;
                sub.Add(Math.Abs(d) < 0.05 ? "remis" : d > 0 ? "jesteś przed nim o " + F1(d) + " pkt" : "wyprzedził Cię o " + F1(-d) + " pkt");
            }
            else if (e.total.HasValue) sub.Add("Ty jeszcze nie skakałeś w tej części");
        }
        toastSub = string.Join(" · ", sub.ToArray());
        string det = Model.Detail(e);
        if (det != "") toastSub += "\n" + det;
        toastUntil = DateTime.Now.AddSeconds(10);
        noteTimer.Stop(); var nx = noteUntil > toastUntil || noteUntil < DateTime.Now ? toastUntil : noteUntil;
        noteTimer.Interval = Math.Max(50, (int)(nx - DateTime.Now).TotalMilliseconds + 50); noteTimer.Start();
        Log("Nakładka: skok rywala - " + toastBig + (toastSub != "" ? " (" + toastSub.Replace("\n", " · ") + ")" : ""), true);
    }

    static string Stage(int s) { return s == 0 ? "kwalifikacje" : s + ". seria"; }
    static string HillName(string h) { return Regex.Replace(h ?? "", @"\s+", " ").Trim(); }

    // ------------------------------------------------------------------ rysowanie
    void Draw(List<Block> blocks)
    {
        using (var bmp = Compose(blocks, sc))
        {
            // srodek u gory ekranu, pod linia z belka (nie zaslania paska z wynikiem na dole)
            int px = (scrW - bmp.Width) / 2, py = (int)(96 * sc);
            IntPtr old = DpiOn();
            try { win.SetBitmap(bmp, px, py); } finally { DpiOff(old); }
        }
    }

    static Bitmap Compose(List<Block> blocks, float s)
    {
        using (var fLabel = new Font("Segoe UI", 10.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var fBig0 = new Font("Segoe UI", 34f * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var fMid = new Font("Segoe UI", 22f * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var fSub = new Font("Segoe UI", 13.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var fRow = new Font("Segoe UI", 15f * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var fRowS = new Font("Segoe UI", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var measure = new Bitmap(1, 1))
        using (var mg = Graphics.FromImage(measure))
        {
            mg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float pad = 14 * s, gap = 8 * s, bar = 6 * s;
            int[] colW = new int[7];
            var heights = new List<float>(); float width = 300 * s;
            foreach (var b in blocks)
            {
                var fBig = b.mid ? fMid : fBig0;
                float h = pad, w = mg.MeasureString(b.label, fLabel).Width;
                h += fLabel.Height + 2 * s;
                if (!string.IsNullOrEmpty(b.big)) { w = Math.Max(w, mg.MeasureString(b.big, fBig).Width); h += fBig.Height; }
                if (b.rows != null)
                {
                    foreach (var r in b.rows)
                        if (r.Length > 1)
                            for (int i = 0; i < r.Length; i++)
                                colW[i] = Math.Max(colW[i], (int)mg.MeasureString(r[i], i < 4 ? fRow : fRowS).Width + (int)(10 * s));
                    w = Math.Max(w, colW.Sum());
                    foreach (var r in b.rows)
                        if (r.Length == 1) { w = Math.Max(w, colW[0] + mg.MeasureString(r[0], fRowS).Width); h += fRowS.Height + 4 * s; }
                        else h += fRow.Height + 4 * s;
                }
                if (!string.IsNullOrEmpty(b.sub)) { foreach (var ln in b.sub.Split('\n')) { w = Math.Max(w, mg.MeasureString(ln, fSub).Width); h += fSub.Height; } h += 2 * s; }
                h += pad - 2 * s;
                heights.Add(h); width = Math.Max(width, w + 2 * pad + bar);
            }
            int W = (int)Math.Ceiling(width), H = (int)Math.Ceiling(heights.Sum() + gap * (blocks.Count - 1));
            var bmp = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                float y = 0;
                using (var bg = new SolidBrush(Color.FromArgb(218, 14, 28, 70)))
                using (var white = new SolidBrush(Color.White))
                using (var dim = new SolidBrush(Color.FromArgb(200, 225, 235, 255)))
                for (int k = 0; k < blocks.Count; k++)
                {
                    var b = blocks[k]; float h = heights[k]; var fBig = b.mid ? fMid : fBig0;
                    using (var path = Round(new RectangleF(0, y, W, h), 8 * s)) g.FillPath(bg, path);
                    using (var ab = new SolidBrush(b.accent)) g.FillRectangle(ab, 0, y + 6 * s, bar, h - 12 * s);
                    float x0 = bar + pad, yy = y + pad - 2 * s;
                    using (var lb = new SolidBrush(b.accent)) g.DrawString(b.label, fLabel, lb, x0, yy);
                    yy += fLabel.Height + 2 * s;
                    if (!string.IsNullOrEmpty(b.big)) { g.DrawString(b.big, fBig, white, x0 - 2 * s, yy); yy += fBig.Height; }
                    if (b.rows != null)
                        foreach (var r in b.rows)
                        {
                            // wiersz z jednym polem = szczegoly skoku pod nazwiskiem (belka, wiatr)
                            if (r.Length == 1) { g.DrawString(r[0], fRowS, dim, x0 + colW[0], yy - 2 * s); yy += fRowS.Height + 4 * s; continue; }
                            float x = x0;
                            for (int i = 0; i < r.Length; i++)
                            {
                                bool strong = i < 4;
                                g.DrawString(r[i], strong ? fRow : fRowS, strong ? white : dim, x, yy + (strong ? 0 : 2 * s));
                                x += colW[i];
                            }
                            yy += fRow.Height + 4 * s;
                        }
                    if (!string.IsNullOrEmpty(b.sub)) foreach (var ln in b.sub.Split('\n')) { g.DrawString(ln, fSub, dim, x0, yy); yy += fSub.Height; }
                    y += h + gap;
                }
            }
            return bmp;
        }
    }

    static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    // ------------------------------------------------------------------ obciazenie i pelny ekran
    void Report(bool force)
    {
        var now = DateTime.Now;
        double sec = (now - repAt).TotalSeconds;
        if (sec < 1) return;
        var proc = Process.GetCurrentProcess().TotalProcessorTime;
        long w = work.ElapsedTicks, n = Interlocked.Read(ref netTicks);
        double ownMs = (w - workAt) * 1000.0 / Stopwatch.Frequency + (n - netAt) * 1000.0 / Stopwatch.Frequency;
        double ownPct = ownMs / (sec * 1000) * 100, procPct = (proc - procAt).TotalMilliseconds / (sec * 1000) * 100;
        int rn = renders - rendersAt;
        repAt = now; procAt = proc; workAt = w; netAt = n; rendersAt = renders;
        if (rn == 0 && !force) return;      // nakladka sie nie pokazywala: nie zasmiecamy dziennika
        string txt = "Nakładka: obciążenie " + ownPct.ToString("0.00", Inv) + "% jednego rdzenia procesora (całe okno programu " + procPct.ToString("0.0", Inv) + "%), "
            + rn + " odświeżeń w " + (sec / 60).ToString("0", Inv) + " min, rysowanie śr. " + (renders > 0 ? renderSum / renders : 0).ToString("0.0", Inv) + " ms (maks. " + renderMax.ToString("0.0", Inv) + " ms)";
        // zabezpieczenie: gdyby nakladka zaczela obciazac komputer, wylacza sie do ponownego uruchomienia programu
        if (ownPct > 3 || renderMax > 120)
        {
            off = true; timer.Stop(); try { win.Hide(); } catch { }
            Log(txt + " - za duże obciążenie, wyłączam nakładkę do ponownego uruchomienia programu", false);
        }
        else Log(txt, true);
    }

    void CheckFullscreen()
    {
        if (warnedFs) return;
        int st;
        try { if (SHQueryUserNotificationState(out st) != 0) return; } catch { return; }
        if (st == 3)     // QUNS_RUNNING_D3D_FULL_SCREEN: gra w trybie pelnoekranowym "exclusive"
        {
            warnedFs = true;
            Log("Gra działa w trybie pełnoekranowym (exclusive). Jeśli nie widzisz nakładki, ustaw w grze okno bez ramek albo okno 1920x1080.", false);
        }
    }

    void Log(string text, bool ok)
    {
        if (gui == null) { Console.WriteLine(text); return; }
        gui.AddLog(Time() + (ok ? "  OK  " : "  !!  ") + text, ok ? Color.FromArgb(110, 220, 140) : Color.FromArgb(255, 190, 90));
    }
    static string Time() { return DateTime.Now.ToString("HH:mm:ss"); }

    // ------------------------------------------------------------------ pomocnicze
    internal static string Str(Dictionary<string, object> d, string k)
    {
        object v; if (d == null || !d.TryGetValue(k, out v) || v == null) return "";
        return Convert.ToString(v, Inv);
    }
    internal static double? Num(Dictionary<string, object> d, string k)
    {
        object v; if (d == null || !d.TryGetValue(k, out v) || v == null) return null;
        if (v is string) { double x; return double.TryParse((string)v, NumberStyles.Float, Inv, out x) ? (double?)x : null; }
        if (v is bool) return null;
        try { return Convert.ToDouble(v, Inv); } catch { return null; }
    }
    static double UnixNow() { return (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds; }
    static string F1(double x) { return x.ToString("0.0", Inv); }
    static string M(double x) { return Math.Max(0, x).ToString("0.0", Inv) + " m"; }

    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    static IntPtr DpiOn() { try { return SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { return IntPtr.Zero; } }
    static void DpiOff(IntPtr old) { if (old == IntPtr.Zero) return; try { SetThreadDpiAwarenessContext(old); } catch { } }
}

// ---------------------------------------------------------------------- okno warstwowe (przezroczyste, nieklikalne)
class OverlayWindow : Form
{
    public OverlayWindow()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        Text = "DSJ4 Live - nakładka";
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // WS_EX_LAYERED | WS_EX_TRANSPARENT (klik przechodzi do gry) | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
            cp.ExStyle |= 0x80000 | 0x20 | 0x8 | 0x80 | 0x8000000;
            return cp;
        }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; }   // WM_NCHITTEST: HTTRANSPARENT
        if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }    // WM_MOUSEACTIVATE: MA_NOACTIVATE
        base.WndProc(ref m);
    }

    public void SetBitmap(Bitmap bmp, int x, int y)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hb = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hb = bmp.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(mem, hb);
            var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
            var src = new POINT(); var dst = new POINT { x = x, y = y };
            var bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref bf, 2);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screen);
            if (hb != IntPtr.Zero) { SelectObject(mem, old); DeleteObject(hb); }
            DeleteDC(mem);
        }
        if (!Visible) Show();
        // gra tez moze byc "zawsze na wierzchu": przy kazdym pokazaniu wracamy na sama gore, bez aktywowania
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040);
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

// ---------------------------------------------------------------------- dane konkursow (jak build/analyze na tablicy)
class Ev
{
    public string uid, nick, hill, kind, file; public bool res, fin, fall; public double ts, dist;
    public double[] d; public double? total; public int? place, series;
    public int? gate, gateStart, gateJury, gateChange, juryD; public double? gatePts, windPts, windMs; public string windDir;
}
class Seg { public double? total, d; public int? place; public Ev ev; }
class Analysis { public Seg qual; public Dictionary<int, Seg> s = new Dictionary<int, Seg>(); public int max; public double? total; public bool done; }
class Visit { public string nick, key, id, hill; public List<Ev> res = new List<Ev>(), jmp = new List<Ev>(); public bool later; public bool? qOn; }
class Player { public string nick; public Analysis P; public Visit v; }
class Comp { public string id, key, hill; public int idx; public Dictionary<string, Player> players = new Dictionary<string, Player>(); }
class HillData { public double k, mv; public double? hs, head, tail; public bool est; }
class BeatResult { public string stage, who, sure; public double T, need; }
class StageInfo { public string compId; public int stage; }

class Model
{
    public string admin = "", meNick = "";
    public bool meQ = true;      // ustawienie "kwalifikacje" z tego komputera (gdy w pokoju nie ma jeszcze "hello")
    readonly HashSet<string> uids = new HashSet<string>();
    readonly List<Ev> evs = new List<Ev>();
    readonly List<Dictionary<string, object>> hills = new List<Dictionary<string, object>>();
    readonly List<Dictionary<string, object>> runs = new List<Dictionary<string, object>>();
    readonly List<Dictionary<string, object>> ctrl = new List<Dictionary<string, object>>();
    readonly Dictionary<string, KeyValuePair<double, bool>> helloQ = new Dictionary<string, KeyValuePair<double, bool>>();
    const int AdvQ = 50;

    static string S(Dictionary<string, object> d, string k) { return Nakladka.Str(d, k); }
    static double? N(Dictionary<string, object> d, string k) { return Nakladka.Num(d, k); }
    static double[] Arr(Dictionary<string, object> d, string k)
    {
        object v; if (!d.TryGetValue(k, out v) || v == null) return null;
        var a = v as System.Collections.IEnumerable; if (a == null || v is string) return null;
        var l = new List<double>(); foreach (var x in a) { try { l.Add(Convert.ToDouble(x, CultureInfo.InvariantCulture)); } catch { } }
        return l.ToArray();
    }
    static bool Near(double a, double b) { return Math.Abs(a - b) < 0.06; }

    // kto jest w tej sesji (program wlaczony, cokolwiek wyslal w ostatnich 6 h) i co robi teraz (belka / lot)
    readonly Dictionary<string, double> seen = new Dictionary<string, double>();
    readonly Dictionary<string, KeyValuePair<string, DateTime>> liveSt = new Dictionary<string, KeyValuePair<string, DateTime>>();
    public IEnumerable<string> Connected(string me)
    {
        double lim = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds - 6 * 3600;
        return seen.Where(kv => kv.Key != me && kv.Key != "" && kv.Value >= lim).Select(kv => kv.Key).OrderBy(x => x);
    }
    public IEnumerable<string> Recent(string me, int minutes)
    {
        double lim = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds - minutes * 60;
        return seen.Where(kv => kv.Key != me && kv.Key != "" && kv.Value >= lim).Select(kv => kv.Key).OrderBy(x => x);
    }
    public int SeenAgoMin(string nick)
    {
        double t; if (!seen.TryGetValue(nick, out t)) return -1;
        return Math.Max(0, (int)(((DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds - t) / 60));
    }
    // stan na zywo liczony od chwili odebrania (zegary komputerow moga sie roznic)
    public string LiveState(string nick)
    {
        KeyValuePair<string, DateTime> x; if (!liveSt.TryGetValue(nick, out x)) return "";
        double age = (DateTime.Now - x.Value).TotalSeconds;
        if (x.Key == "belka" && age < 120) return "belka";
        if (x.Key == "lot" && age < 60) return "lot";
        if (x.Key == "zawody" && age < 600) return "zawody";
        return "";
    }

    public Ev Add(Dictionary<string, object> d) { return Add(d, false); }
    public Ev Add(Dictionary<string, object> d, bool live)
    {
        if (N(d, "v") != 1 || S(d, "uid") == "") return null;
        string t = S(d, "t");
        if (t != "arch" && !uids.Contains(S(d, "uid")))
        {
            string nk = S(d, "nick"); double tsx = N(d, "ts") ?? 0;
            double old; if (nk != "" && t != "opt" && t != "chat" && (!seen.TryGetValue(nk, out old) || old < tsx)) seen[nk] = tsx;
            if (live && nk != "")
            {
                if (t == "state") liveSt[nk] = new KeyValuePair<string, DateTime>(S(d, "st"), DateTime.Now);
                else if (t == "run") liveSt[nk] = new KeyValuePair<string, DateTime>("lot", DateTime.Now);
                else if (t == "jump") liveSt[nk] = new KeyValuePair<string, DateTime>("skok", DateTime.Now);
            }
        }
        if (t == "arch")
        {
            object items; if (d.TryGetValue("items", out items) && items is System.Collections.IEnumerable)
                foreach (var x in (System.Collections.IEnumerable)items) { var dx = x as Dictionary<string, object>; if (dx != null) Add(dx); }
            return null;
        }
        if (!uids.Add(S(d, "uid"))) return null;
        double ts = N(d, "ts") ?? 0;
        string nick = S(d, "nick");
        if (t == "jump")
        {
            var e = new Ev { uid = S(d, "uid"), nick = nick, hill = S(d, "hill"), ts = ts, total = N(d, "total"), fall = S(d, "fall").ToLowerInvariant() == "true" };
            e.d = Arr(d, "dists"); double? dist = N(d, "dist");
            if (e.d == null || e.d.Length == 0) e.d = dist.HasValue ? new[] { dist.Value } : new double[0];
            if (e.d.Length == 0) return null;
            e.dist = e.d[e.d.Length - 1];
            var pl = N(d, "place"); if (pl.HasValue) e.place = (int)pl.Value;
            Func<string, int?> I = k => { var x = N(d, k); return x.HasValue ? (int?)(int)x.Value : null; };
            e.gate = I("gate"); e.gateStart = I("gate_start"); e.gateJury = I("gate_jury"); e.gateChange = I("gate_change"); e.juryD = I("gate_jury_d");
            e.gatePts = N(d, "gate_pts"); e.windPts = N(d, "wind_pts");
            // wiatr w m/s i kierunek: ze startu (wiadomosc "run") tego samego skoku
            var run = runs.LastOrDefault(r => S(r, "nick") == nick && (N(r, "ts") ?? 0) <= ts + 5 && ts - (N(r, "ts") ?? 0) <= 150);
            if (run != null) { e.windMs = N(run, "wind_ms"); e.windDir = S(run, "wind_dir"); if (!e.gateJury.HasValue) { var gj = N(run, "gate_jury"); if (gj.HasValue) e.gateJury = (int)gj.Value; } }
            // ten sam skok wyslany dwa razy: zostaje pierwszy
            foreach (var x in evs)
                if (!x.res && x.nick == nick && Math.Abs(x.ts - ts) <= 300 && x.d.Length == e.d.Length && x.d.Zip(e.d, (a, b) => Near(a, b)).All(z => z)
                    && (!x.total.HasValue || !e.total.HasValue || Math.Abs(x.total.Value - e.total.Value) < 0.06)) return null;
            Insert(e); return e;
        }
        if (t == "")
        {
            string kind = S(d, "kind"); if (kind == "") return null;
            var e = new Ev { uid = S(d, "uid"), nick = nick, hill = S(d, "hill"), ts = ts, res = true, kind = kind, total = N(d, "total"), file = S(d, "file") };
            e.d = Arr(d, "jumps") ?? new double[0];
            var se = N(d, "series"); if (se.HasValue) e.series = (int)se.Value;
            var pl = N(d, "place"); if (pl.HasValue) e.place = (int)pl.Value;
            e.fin = S(d, "final").ToLowerInvariant() == "true" || Regex.IsMatch(Fold(e.file), "koncow|final");
            Insert(e); return e;
        }
        if (t == "hill") { hills.Add(d); return null; }
        if (t == "run")
        {
            runs.Add(d);
            // start doszedl po skoku (kolejnosc z serwera): dopisujemy wiatr do skoku
            foreach (var j in evs) if (!j.res && j.nick == nick && !j.windMs.HasValue && j.ts + 5 >= ts && j.ts - ts <= 150) { j.windMs = N(d, "wind_ms"); j.windDir = S(d, "wind_dir"); }
            return null;
        }
        if (t == "hello")
        {
            object q; if (d.TryGetValue("q", out q) && q is bool)
            {
                KeyValuePair<double, bool> old;
                if (!helloQ.TryGetValue(nick, out old) || old.Key <= ts) helloQ[nick] = new KeyValuePair<double, bool>(ts, (bool)q);
            }
            return null;
        }
        if (t == "reset" || t == "restore" || t == "cut" || t == "uncut") ctrl.Add(d);
        return null;
    }

    void Insert(Ev e)
    {
        int i = evs.Count; while (i > 0 && evs[i - 1].ts > e.ts) i--;
        evs.Insert(i, e);
    }

    // wyczyszczenie tablicy (reset) i czyszczenie sezonu (cut) jak na tablicy
    Func<double, bool> Valid()
    {
        double R = 0;
        foreach (var c in ctrl.OrderBy(c => N(c, "ts") ?? 0))
        {
            string t = S(c, "t");
            if (t == "reset") R = N(c, "ts") ?? 0;
            if (t == "restore" && (admin == "" || S(c, "by") == admin)) R = N(c, "reset_to") ?? 0;
        }
        var un = new HashSet<string>(ctrl.Where(c => S(c, "t") == "uncut").Select(c => S(c, "cut")));
        var cuts = ctrl.Where(c => S(c, "t") == "cut" && !un.Contains(S(c, "uid")) && N(c, "from").HasValue).Select(c => new[] { N(c, "from").Value, N(c, "ts") ?? 0 }).ToList();
        return ts => ts >= R && !cuts.Any(c => ts >= c[0] && ts <= c[1]);
    }

    public static string Fold(string s)
    {
        var n = (s ?? "").Normalize(NormalizationForm.FormD); var sb = new StringBuilder();
        foreach (char c in n) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Replace('ł', 'l').Replace('Ł', 'l').ToLowerInvariant();
    }
    public static string Hk(string h)
    {
        var f = Fold(h);
        var m = Regex.Match(f, @"(?:hs|k)\s?(\d{2,3})"); if (m.Success) return "hs" + m.Groups[1].Value;
        var w = Regex.Match(f, "[a-z]{3,}"); return w.Success ? w.Value : "";
    }

    static bool Fin(Visit v) { return v.res.Any(x => x.kind == "comp" && x.fin); }
    static bool Dnq(Visit v) { return !v.res.Any(x => x.kind == "comp") && v.res.Any(x => x.kind == "qual" && x.place > AdvQ); }
    static int SerDone(Visit v)
    {
        int m = 0; foreach (var x in v.res) if (x.kind == "comp") m = Math.Max(m, x.series ?? 0);
        int ones = 0; foreach (var j in v.jmp) { if (j.d.Length >= 2) m = Math.Max(m, j.d.Length); else ones++; }
        if (ones >= 2) m = Math.Max(m, 1); return m;
    }

    public List<Visit> Visits(string nick)
    {
        var ok = Valid();
        var vs = new List<Visit>(); Visit cur = null; var occ = new Dictionary<string, int>();
        foreach (var e in evs)
        {
            if (e.nick != nick || !ok(e.ts)) continue;
            string k = Hk(e.hill);
            if (k == "") { if (cur == null) continue; k = cur.key; }
            bool restart = cur != null && k == cur.key && Fin(cur) && (!e.res || !e.fin);
            if (cur == null || k != cur.key || restart)
            {
                int n; occ.TryGetValue(k, out n); occ[k] = ++n;
                cur = new Visit { nick = nick, key = k, id = k + "#" + n, hill = e.hill }; vs.Add(cur);
            }
            if (e.res) { cur.res.Add(e); cur.hill = e.hill; } else { cur.jmp.Add(e); if (cur.res.Count == 0 && e.hill != "") cur.hill = e.hill; }
        }
        for (int i = 0; i < vs.Count; i++) vs[i].later = i < vs.Count - 1;
        KeyValuePair<double, bool> hq; bool hasHq = helloQ.TryGetValue(nick, out hq);
        if (!hasHq && nick == meNick) { hq = new KeyValuePair<double, bool>(0, meQ); hasHq = true; }
        bool? q = null;
        foreach (var v in vs)
        {
            v.qOn = hasHq ? hq.Value : q;
            int ones = v.jmp.Count(j => j.d.Length == 1);
            bool ser = v.res.Any(x => x.kind == "comp") || v.jmp.Any(j => j.d.Length >= 2);
            if (v.res.Any(x => x.kind == "qual") || ones >= 2) q = true; else if (ser && q == null && ones <= 1) q = false;
        }
        return vs;
    }

    public static Analysis Analyze(Visit v)
    {
        var P = new Analysis();
        var used = new HashSet<Ev>();
        Func<double, Ev> take = dd => { var j = v.jmp.FirstOrDefault(x => !used.Contains(x) && Near(x.dist, dd)); if (j != null) used.Add(j); return j; };
        var qr = v.res.LastOrDefault(r => r.kind == "qual");
        if (qr != null) { var j = qr.d.Length > 0 ? take(qr.d[0]) : null; P.qual = new Seg { total = qr.total, place = qr.place, ev = j, d = qr.d.Length > 0 ? qr.d[0] : (double?)null }; }
        var cr = v.res.Where(r => r.kind == "comp").ToList();
        var byS = new Dictionary<int, Ev>();
        foreach (var r in cr) { int s = r.series ?? 0; Ev o; if (!byS.TryGetValue(s, out o) || o.ts <= r.ts) byS[s] = r; }
        Ev top = null; foreach (var r in cr) if (top == null || (r.series ?? 0) > (top.series ?? 0) || ((r.series ?? 0) == (top.series ?? 0) && r.ts >= top.ts)) top = r;
        if (top != null)
            for (int s = 1; s <= (top.series ?? 0); s++)
            {
                Ev j = s - 1 < top.d.Length ? take(top.d[s - 1]) : null; Ev r; byS.TryGetValue(s, out r);
                P.s[s] = new Seg { total = r != null ? r.total : (s == top.series ? top.total : (j != null ? j.total : null)), place = r != null ? r.place : (j != null ? j.place : null), ev = j, d = s - 1 < top.d.Length ? top.d[s - 1] : (j != null ? j.dist : (double?)null) };
            }
        var rest = v.jmp.Where(j => !used.Contains(j)).ToList();
        foreach (var j in rest.Where(x => x.d.Length >= 2).ToList())
        {
            int n = j.d.Length;
            if (!P.s.ContainsKey(n)) P.s[n] = new Seg { total = j.total, place = j.place, ev = j, d = j.dist };
            if (!P.s.ContainsKey(1))
            {
                var j1 = rest.FirstOrDefault(x => x.d.Length == 1 && !used.Contains(x) && Near(x.dist, j.d[0]));
                P.s[1] = new Seg { total = j1 != null ? j1.total : null, place = j1 != null ? j1.place : null, ev = j1, d = j.d[0] };
                if (j1 != null) used.Add(j1);
            }
            used.Add(j);
        }
        var ones = rest.Where(j => j.d.Length == 1 && !used.Contains(j)).ToList();
        if (ones.Count > 0)
        {
            Func<Ev, Seg> sg = e => new Seg { total = e.total, place = e.place, ev = e, d = e.dist };
            if (P.s.ContainsKey(1)) { if (P.qual == null) P.qual = sg(ones[ones.Count - 1]); }
            else if (ones.Count == 1 && P.qual == null && v.qOn == true) P.qual = sg(ones[0]);
            else
            {
                if (ones.Count >= 2 && P.qual == null) P.qual = sg(ones[ones.Count - 2]);
                P.s[1] = sg(ones[ones.Count - 1]);
            }
        }
        P.max = P.s.Count > 0 ? P.s.Keys.Max() : 0;
        P.total = P.max > 0 ? P.s[P.max].total : null;
        P.done = Fin(v) || v.later;
        return P;
    }

    IEnumerable<string> Nicks() { return evs.Select(e => e.nick).Where(n => n != "").Distinct(); }

    Comp MakeComp(string id, string key, string hill, int idx)
    {
        var c = new Comp { id = id, key = key, hill = hill, idx = idx };
        foreach (var n in Nicks())
        {
            var vs = Visits(n);
            var v = id != null ? vs.FirstOrDefault(x => x.id == id) : (idx < vs.Count ? vs[idx] : null);
            if (v == null) continue;
            c.players[n] = new Player { nick = n, v = v, P = Analyze(v) };
            if (string.IsNullOrEmpty(c.hill)) c.hill = v.hill;
        }
        return c;
    }

    // konkurs, w ktorym gracz jest teraz (na belce / w locie)
    public Comp CurrentComp(string me, Dictionary<string, object> cond, bool qMine)
    {
        var my = Visits(me); var cur = my.Count > 0 ? my[my.Count - 1] : null;
        string ch = S(cond, "hill"); double? hs = N(cond, "hs");
        string condKey = Hk(ch != "" ? ch : (hs.HasValue ? "HS" + hs.Value : ""));
        int series = (int)(N(cond, "series") ?? 0);
        bool fresh = cur == null || (condKey != "" && condKey != cur.key) || Fin(cur) || Dnq(cur) || (series > 0 && series <= SerDone(cur));
        Comp c;
        if (fresh)
        {
            string id = condKey != "" ? condKey + "#" + (my.Count(v => v.key == condKey) + 1) : null;
            c = MakeComp(id, condKey, ch, my.Count);
            c.players[me] = new Player { nick = me, P = new Analysis(), v = new Visit { nick = me, key = condKey, id = id, qOn = qMine } };
        }
        else c = MakeComp(cur.id, cur.key, cur.hill, my.Count - 1);
        if (c.players.ContainsKey(me)) c.players[me].v.qOn = qMine;
        if (string.IsNullOrEmpty(c.hill)) c.hill = ch != "" ? ch : (hs.HasValue ? "HS" + hs.Value : "");
        return c;
    }

    // ostatni konkurs gracza (ekran wynikow, po skoku)
    public Comp LatestComp(string me)
    {
        var my = Visits(me); if (my.Count == 0) return null;
        var cur = my[my.Count - 1];
        return MakeComp(cur.id, cur.key, cur.hill, my.Count - 1);
    }

    public BeatResult ToBeat(Comp c, string me)
    {
        Player mp; if (!c.players.TryGetValue(me, out mp)) return null;
        var P = mp.P; if (P.done) return null;
        bool inQ = P.max == 0 && P.qual == null && mp.v.qOn == true;
        int s = P.max + 1; double bas = P.max > 0 ? (P.total ?? 0) : 0;
        double? T = null; string who = null, sure = null;
        foreach (var kv in c.players)
        {
            if (kv.Key == me) continue; var R = kv.Value.P;
            if (inQ) { if (R.qual != null && R.qual.total.HasValue && (T == null || R.qual.total > T)) { T = R.qual.total; who = kv.Key; } continue; }
            Seg a; double? t = R.s.TryGetValue(s, out a) ? a.total : null;
            if (t.HasValue) { if (T == null || t > T) { T = t; who = kv.Key; } }
            else if (R.done && R.max > 0 && R.max < s && P.max >= R.max) sure = kv.Key;
        }
        string stage = inQ ? "kwalifikacje" : s + ". seria";
        if (T == null) return sure != null ? new BeatResult { stage = stage, sure = sure } : null;
        return new BeatResult { stage = stage, who = who, T = T.Value, need = T.Value - bas + 0.1 };
    }

    // dane skoczni z ekranu "Nastepne zawody"; bez nich K i wartosc metra szacujemy z HS (jak tablica)
    public HillData HillCalc(string key, string hill, Dictionary<string, object> cond)
    {
        Dictionary<string, object> h = null;
        foreach (var x in hills) if (Hk(S(x, "hill")) == key) h = x;
        if (h != null && N(h, "k").HasValue && N(h, "mv").HasValue)
            return new HillData { k = N(h, "k").Value, mv = N(h, "mv").Value, hs = N(h, "hs"), head = N(h, "head"), tail = N(h, "tail") };
        double? hs = (h != null ? N(h, "hs") : null) ?? N(cond, "hs");
        if (!hs.HasValue) { var m = Regex.Match(hill ?? "", @"HS\s?(\d{2,3})", RegexOptions.IgnoreCase); if (m.Success) hs = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); }
        if (!hs.HasValue) return null;
        double k = Math.Round(hs.Value / (hs.Value >= 185 ? 1.2 : 1.12)), mv = k >= 170 ? 1.2 : k >= 100 ? 1.8 : k >= 80 ? 2.0 : 2.2;
        return new HillData { k = k, mv = mv, hs = hs, head = h != null ? N(h, "head") : null, tail = h != null ? N(h, "tail") : null, est = true };
    }

    public class Need { public double zero; public double? tail, head; }
    const double Judges = 54;   // zakladana suma not sedziow (3 x 18), jak na tablicy
    public static Need NeedDist(double need, HillData H, Dictionary<string, object> run)
    {
        Func<double, double, double> distFor = (gp, wp) => { double b = H.k >= 170 ? 120 : 60; return H.k + (need - b - Judges - gp - wp) / H.mv; };
        double? g = N(run, "gate"), gs = N(run, "gate_start");
        bool coach = g.HasValue && gs.HasValue && g < gs;
        double gp0 = N(run, "gate_pts") ?? 0;
        double? mn = H.hs.HasValue ? Math.Round(H.hs.Value * 9.5) / 10 : (double?)null;
        Func<double, double> one = wp =>
        {
            double d = distFor(gp0, wp);
            if (coach && gp0 > 0 && mn.HasValue && d < mn.Value) d = Math.Min(distFor(0, wp), mn.Value);
            return d;
        };
        var o = new Need { zero = one(0) };
        double v = N(run, "wind_ms") ?? 0;
        if (v != 0 && H.tail.HasValue) o.tail = one(H.tail.Value * v);
        if (v != 0 && H.head.HasValue) o.head = one(-H.head.Value * v);
        return o;
    }

    // "belka 11 (trener −1, z 12) +3.2 pkt · wiatr 1.2 m/s pod narty −4.1 pkt" (jak na tablicy: trener = zmiana w trakcie
    // odliczania tego skoku, jury = inna belka startowa niz u poprzedniego skoczka)
    public static string Detail(Ev e)
    {
        if (e == null) return "";
        var inv = CultureInfo.InvariantCulture;
        Func<double, string> sg = x => (x > 0 ? "+" : x < 0 ? "−" : "") + Math.Abs(x).ToString("0.0", inv);
        var parts = new List<string>();
        if (e.gate.HasValue)
        {
            var tags = new List<string>();
            // jury (automatycznie, w grze "Belka 4 (+1)") osobno od zmiany trenera (gracz obniza belke przed startem)
            int coach = e.gateStart.HasValue && e.gate < e.gateStart ? e.gateStart.Value - e.gate.Value : 0;
            int jd = e.juryD ?? (e.gateChange.HasValue ? e.gateChange.Value + coach : 0);
            if (jd != 0) tags.Add("jury " + (jd > 0 ? "+" : "−") + Math.Abs(jd));
            else if (e.gateJury.HasValue && e.gateStart.HasValue && e.gateJury != e.gateStart) tags.Add("jury: z " + e.gateJury.Value);
            if (coach > 0) tags.Add("trener −" + coach + ", z " + e.gateStart.Value);
            string g = "belka " + e.gate.Value + (tags.Count > 0 ? " (" + string.Join(", ", tags.ToArray()) + ")" : "");
            if (e.gatePts.HasValue && Math.Abs(e.gatePts.Value) >= 0.05) g += " " + sg(e.gatePts.Value) + " pkt";
            else if (e.gateStart.HasValue && e.gate < e.gateStart) g += " 0 pkt (bez 95% HS)";
            parts.Add(g);
        }
        string dir = e.windDir == "head" ? "pod narty" : e.windDir == "tail" ? "w plecy" : null;
        if (dir == null && e.windPts.HasValue && Math.Abs(e.windPts.Value) >= 0.05) dir = e.windPts.Value < 0 ? "pod narty" : "w plecy";
        if (e.windMs.HasValue || e.windPts.HasValue)
        {
            string w = "wiatr";
            if (e.windMs.HasValue) w += " " + e.windMs.Value.ToString("0.0", inv) + " m/s";
            if (dir != null) w += " " + dir;
            if (e.windPts.HasValue) w += " " + sg(e.windPts.Value) + " pkt";
            parts.Add(w);
        }
        return string.Join(" · ", parts.ToArray());
    }

    // ktora czesc konkursu to byl ten skok (do komunikatu po skoku rywala)
    public StageInfo StageOf(Ev e)
    {
        var vs = Visits(e.nick);
        var v = vs.FirstOrDefault(x => x.jmp.Contains(e)); if (v == null) return null;
        var P = Analyze(v);
        if (P.qual != null && P.qual.ev == e) return new StageInfo { compId = v.id, stage = 0 };
        foreach (var kv in P.s) if (kv.Value.ev == e) return new StageInfo { compId = v.id, stage = kv.Key };
        return null;
    }
    public double? MyAt(string me, string compId, int stage)
    {
        var v = Visits(me).FirstOrDefault(x => x.id == compId); if (v == null) return null;
        var P = Analyze(v);
        if (stage == 0) return P.qual != null ? P.qual.total : null;
        Seg a; return P.s.TryGetValue(stage, out a) ? a.total : null;
    }
}

// ---------------------------------------------------------------------- blokada "Kontynuuj" do czasu eksportu statystyk
// Program (DSJ4-Live.ps1) wysyla "@@STAN {t: blokada, on: true, x, y, w, h, pid}", gdy na ekranie sa koncowe wyniki
// (kwalifikacje, seria, konkurs), a statystyki nie sa jeszcze wyeksportowane, i "on: false", gdy plik powstal.
// W tym czasie klikniecie lewym przyciskiem w prostokat przycisku Kontynuuj (oraz Enter i spacja) nie dociera do gry:
// zatrzymuje je hak systemowy (WH_MOUSE_LL / WH_KEYBOARD_LL), ktory dziala tylko wtedy, gdy gra jest na wierzchu,
// i jest zakladany tylko na czas blokady. Nad przyciskiem pojawia sie wtedy napis "Czekaj, eksportuje statystyki".
// Gra nie moze sie zablokowac: blokada trwa najwyzej 15 s (potem 20 s przerwy), znika po zatrzymaniu programu
// i po zamknieciu okna, a klikniecia programu (auto-eksport) i reszta ekranu dzialaja normalnie.
class Blokada
{
    const int CoolSec = 20;
    // "eksport": Kontynuuj do zapisania statystyk (najwyzej 50 s); "skok": caly ekran od wyladowania do wyslania skoku (najwyzej 12 s)
    // "rywal": Kontynuuj po koncowych wynikach konkursu, dopoki kolega z sesji nie skonczy tego konkursu
    // (jego wyniki koncowe na tablicy); najwyzej 15 min, 5 klikniec w Kontynuuj = pomin
    string mode = "eksport";
    int MaxSec { get { return mode == "skok" ? 12 : mode == "rywal" ? 15 * 60 : 50; } }
    const int SkipClicks = 5;
    string waitId = "", waitNick = "", waitWhat = "", skippedId = null;
    DateTime holdUntil = DateTime.MinValue, checkAt = DateTime.MinValue;
    readonly OknoGlowne gui;
    readonly OverlayWindow label, frame;      // napis nad przyciskiem i migajaca ramka wokol "Eksportuj statystyki"
    Rectangle erect; DateTime frameUntil = DateTime.MinValue; bool blink, frameGreen;
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 300 };
    readonly HookProc mouseProc, keyProc;      // trzymane w polach: delegat haka nie moze zostac sprzatniety
    IntPtr hookM = IntPtr.Zero, hookK = IntPtr.Zero;
    volatile bool active;
    Rectangle rect; int gamePid;
    DateTime since, coolUntil = DateTime.MinValue, labelUntil = DateTime.MinValue;
    bool mouseEaten; readonly HashSet<int> keysEaten = new HashSet<int>();
    int eaten;
    float sc = 1f;

    public static void Start(OknoGlowne gui)
    {
        try { new Blokada(gui); }
        catch (Exception e) { gui.AddLog(DateTime.Now.ToString("HH:mm:ss") + "  !!  Blokada Kontynuuj nie wystartowała: " + e.Message, Color.FromArgb(255, 190, 90)); }
    }

    Blokada(OknoGlowne gui)
    {
        this.gui = gui;
        IntPtr old = DpiOn();
        try
        {
            label = new OverlayWindow(); var h = label.Handle; try { SetWindowDisplayAffinity(h, 0x11); } catch { }
            frame = new OverlayWindow(); var h2 = frame.Handle; try { SetWindowDisplayAffinity(h2, 0x11); } catch { }
        }
        finally { DpiOff(old); }
        sc = Math.Max(0.6f, GetSystemMetrics(1) / 1080f);
        mouseProc = MouseHook; keyProc = KeyHook;
        tick.Tick += (s, e) => Tick();
        gui.Stan += OnLocal;
        gui.PsStopped += () => { try { gui.BeginInvoke((Action)(() => Off("program zatrzymany"))); } catch { } };
        gui.FormClosed += (s, e) => { Unhook(); try { label.Dispose(); frame.Dispose(); } catch { } };
    }

    void OnLocal(Dictionary<string, object> d)
    {
        if (Nakladka.Str(d, "t") != "blokada") return;
        if (Nakladka.Str(d, "on").ToLowerInvariant() != "true") { Off(Nakladka.Str(d, "why")); return; }
        var now = DateTime.Now;
        string md = Nakladka.Str(d, "mode"); if (md != "skok" && md != "rywal") md = "eksport";
        if (md == "eksport" && now < coolUntil) return;
        string[] wf = null;
        if (md == "rywal")
        {
            if (active) return;
            var f = Nakladka.RivalWait; wf = f != null ? f() : null;
            if (wf == null) { Log("Po konkursie: kolega ma już wyniki tego konkursu na tablicy (albo nie gra teraz), Kontynuuj wolne", true); return; }
            if (wf[0] == skippedId) return;     // ten konkurs juz pominiety 5 kliknieciami
        }
        int x = (int)(Nakladka.Num(d, "x") ?? 0), y = (int)(Nakladka.Num(d, "y") ?? 0), w = (int)(Nakladka.Num(d, "w") ?? 0), h = (int)(Nakladka.Num(d, "h") ?? 0);
        if (w < 20 || h < 10) return;
        rect = new Rectangle(x, y, w, h);
        int ew = (int)(Nakladka.Num(d, "ew") ?? 0), eh = (int)(Nakladka.Num(d, "eh") ?? 0);
        erect = ew > 20 && eh > 10 ? new Rectangle((int)(Nakladka.Num(d, "ex") ?? 0), (int)(Nakladka.Num(d, "ey") ?? 0), ew, eh) : Rectangle.Empty;
        gamePid = (int)(Nakladka.Num(d, "pid") ?? 0);
        if (active) return;                       // ten sam ekran: tylko nowy prostokat przycisku
        mode = md; since = now; eaten = 0;
        if (!Hook()) return;
        active = true; blink = true;
        if (mode == "eksport") { frameGreen = false; DrawFrame(Color.FromArgb(255, 176, 32)); } else erect = Rectangle.Empty;
        if (mode == "rywal")
        {
            waitId = wf[0]; waitNick = wf[1]; waitWhat = wf[2]; checkAt = now.AddSeconds(1);
            Log("Po konkursie: Kontynuuj zablokowane, czekam aż " + waitNick + " skończy ten konkurs (" + waitWhat + "). Pominięcie: " + SkipClicks + " kliknięć w Kontynuuj.", true);
        }
        tick.Start();
    }

    void Tick()
    {
        var now = DateTime.Now;
        if (active && (now - since).TotalSeconds > MaxSec)
        {
            int lim = MaxSec;
            if (mode == "eksport") coolUntil = now.AddSeconds(CoolSec);
            Off("limit " + lim + " s");
            Log(mode == "skok" ? "Blokada po skoku zdjęta po " + lim + " s (skok jeszcze się nie wysłał, szczegóły wyżej w Dzienniku)."
                : mode == "rywal" ? "Blokada po konkursie zdjęta po " + (lim / 60) + " min: " + waitNick + " nadal nie ma wyników tego konkursu na tablicy."
                : "Blokada Kontynuuj zdjęta po " + lim + " s (statystyki nie zostały wyeksportowane). Kliknij w grze Eksportuj statystyki, jeśli chcesz mieć te wyniki na tablicy.", false);
            return;
        }
        if (active && mode == "rywal" && now >= checkAt) { checkAt = now.AddSeconds(1); RivalTick(now); if (!active) return; }
        if (label.Visible && now > labelUntil) label.Hide();
        // ramka Eksportuj: miga (pomaranczowa) w trakcie eksportu, po eksporcie zielona przez chwile
        if (active && mode == "eksport") { blink = !blink; if (blink) DrawFrame(Color.FromArgb(255, 176, 32)); else frame.Hide(); }
        else if (frame.Visible && now > frameUntil) frame.Hide();
        if (!active && !label.Visible && !frame.Visible) tick.Stop();
    }

    // co sekunde: czy kolega juz skonczyl ten konkurs; napis nad Kontynuuj, na kogo czekamy
    void RivalTick(DateTime now)
    {
        var f = Nakladka.RivalWait; var w = f != null ? f() : null;
        if (w == null || w[0] != waitId || w[1] != waitNick)
        {
            if (w != null && w[0] == waitId)
            {
                // ten kolega skonczyl, ale czeka jeszcze ktos inny (sesja na wiecej graczy)
                Log("Po konkursie: " + waitNick + " skończył ten konkurs, czekam jeszcze na " + w[1], true);
                waitNick = w[1]; waitWhat = w[2]; return;
            }
            string who = waitNick;
            Off("rywal skończył");
            Log("Po konkursie: " + who + " skończył ten konkurs, wyniki obu graczy są na tablicy. Kontynuuj odblokowane.", true);
            ShowLabel(who + " skończył konkurs, wyniki są na tablicy. Możesz kliknąć Kontynuuj", Color.FromArgb(40, 200, 90), 4, rect);
            return;
        }
        waitWhat = w[2];
        if (now < holdUntil) return;
        if (!GameOnTop()) { if (label.Visible) label.Hide(); return; }
        ShowLabel("Czekam na wynik: " + waitNick + " (" + waitWhat + ") · Kontynuuj odblokuje się samo", Color.FromArgb(90, 170, 255), 1.6, rect, false);
    }

    void DrawFrame(Color c)
    {
        if (erect.IsEmpty) return;
        int pad = (int)(6 * sc), th = (int)Math.Max(3, 5 * sc);
        int W = erect.Width + 2 * pad, H = erect.Height + 2 * pad;
        using (var bmp = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            using (var pen = new Pen(c, th))
            using (var fill = new SolidBrush(Color.FromArgb(frameGreen ? 70 : 0, c)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                g.FillRectangle(fill, th, th, W - 2 * th, H - 2 * th);
                g.DrawRectangle(pen, th / 2f, th / 2f, W - th, H - th);
            }
            IntPtr old = DpiOn();
            try { frame.SetBitmap(bmp, erect.X - pad, erect.Y - pad); } finally { DpiOff(old); }
        }
    }

    void Off(string why)
    {
        bool was = active;
        active = false;
        Unhook();
        if (was && why == "wyeksportowano")
        {
            // zielony blysk ramki Eksportuj i napis, ze juz mozna kliknac Kontynuuj
            frameGreen = true; frameUntil = DateTime.Now.AddSeconds(2.5); DrawFrame(Color.FromArgb(40, 200, 90));
            ShowLabel("Statystyki wyeksportowane" + (eaten > 0 ? ", możesz kliknąć Kontynuuj" : ""), Color.FromArgb(40, 200, 90), 2.5, erect.IsEmpty ? rect : erect);
            tick.Start();
        }
        else { if (label.Visible) label.Hide(); if (frame.Visible) frame.Hide(); }
        if (was && eaten > 0 && mode == "rywal") Log("Blokada po konkursie: zatrzymano " + eaten + " " + (eaten == 1 ? "kliknięcie" : "kliknięć") + " (" + why + ")", true);
        else if (was && eaten > 0) Log((mode == "skok" ? "Blokada po skoku" : "Blokada Kontynuuj") + ": zatrzymano " + eaten + " " + (eaten == 1 ? "kliknięcie" : "kliknięć") + " przed eksportem statystyk (" + why + ")", true);
    }

    bool GameOnTop()
    {
        if (gamePid == 0) return true;
        try { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return (int)pid == gamePid; } catch { return false; }
    }

    // ---------------------------------------------------------------- haki (watek okna, musza byc bardzo szybkie)
    IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == 0x0201)          // WM_LBUTTONDOWN
                {
                    mouseEaten = false;
                    var m = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    if (active && (m.flags & 1) == 0 && rect.Contains(m.x, m.y) && GameOnTop())   // flaga 1 = klik programu (auto-eksport)
                    {
                        mouseEaten = true; Eaten();
                        return new IntPtr(1);
                    }
                }
                else if (msg == 0x0202 && mouseEaten) { mouseEaten = false; return new IntPtr(1); }   // WM_LBUTTONUP do polknietego klikniecia
            }
        }
        catch { }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    IntPtr KeyHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                int vk = (int)k.vk;
                if (vk == 0x0D || vk == 0x20 || (vk == 0x1B && mode == "skok"))      // Enter, spacja (po skoku tez Esc)
                {
                    bool down = msg == 0x0100 || msg == 0x0104, up = msg == 0x0101 || msg == 0x0105;
                    if (down && active && (k.flags & 0x10) == 0 && GameOnTop()) { if (keysEaten.Add(vk)) Eaten(); return new IntPtr(1); }
                    if (up && keysEaten.Remove(vk)) return new IntPtr(1);
                }
            }
        }
        catch { }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    void Eaten()
    {
        eaten++;
        if (mode == "rywal")
        {
            try { gui.BeginInvoke((Action)(RivalEaten)); } catch { }
            return;
        }
        try { gui.BeginInvoke((Action)(() => { if (active) ShowLabel(mode == "skok" ? "Czekaj, zapisuję skok na tablicy…" : "Najpierw eksport statystyk (miga przycisk Eksportuj)…", Color.FromArgb(255, 176, 32), 3, mode == "skok" ? new Rectangle(rect.X, rect.Y + (int)(150 * sc), rect.Width, 10) : rect); })); } catch { }
    }

    // klikniecie w Kontynuuj w czasie czekania na kolege: po 5 kliknieciach puszczamy (kolega wyszedl, cos sie zacielo)
    void RivalEaten()
    {
        if (!active || mode != "rywal") return;
        if (eaten >= SkipClicks)
        {
            skippedId = waitId; string who = waitNick;
            Off("pominięto " + SkipClicks + " kliknięciami");
            Log("Po konkursie: pominięto czekanie na " + who + " (" + SkipClicks + " kliknięć w Kontynuuj). Jego wyniki tego konkursu mogą nie być na tablicy.", false);
            ShowLabel("Pominięto czekanie na " + who + ", kliknij Kontynuuj jeszcze raz", Color.FromArgb(255, 176, 32), 3, rect);
            return;
        }
        int left = SkipClicks - eaten;
        ShowLabel("Czekam na wynik: " + waitNick + " (" + waitWhat + ") · pominąć? kliknij Kontynuuj jeszcze " + left + (left == 1 ? " raz" : " razy"), Color.FromArgb(255, 176, 32), 3, rect);
    }

    bool Hook()
    {
        if (hookM != IntPtr.Zero) return true;
        IntPtr mod = GetModuleHandle(null);
        hookM = SetWindowsHookEx(14, mouseProc, mod, 0);      // WH_MOUSE_LL
        if (hookM == IntPtr.Zero) { Log("Blokada Kontynuuj: nie udało się założyć haka myszy (błąd " + Marshal.GetLastWin32Error() + ")", false); return false; }
        hookK = SetWindowsHookEx(13, keyProc, mod, 0);        // WH_KEYBOARD_LL (bez niego blokada dziala tylko na mysz)
        return true;
    }

    void Unhook()
    {
        if (hookM != IntPtr.Zero) { try { UnhookWindowsHookEx(hookM); } catch { } hookM = IntPtr.Zero; }
        if (hookK != IntPtr.Zero) { try { UnhookWindowsHookEx(hookK); } catch { } hookK = IntPtr.Zero; }
        mouseEaten = false; keysEaten.Clear();
    }

    void ShowLabel(string text, Color accent, double sec, Rectangle over) { ShowLabel(text, accent, sec, over, true); }
    void ShowLabel(string text, Color accent, double sec, Rectangle over, bool hold)
    {
        labelUntil = DateTime.Now.AddSeconds(sec);
        if (hold) holdUntil = labelUntil;     // napis na chwile (klikniecie, eksport): staly napis czekania go nie zaslania
        using (var f = new Font("Segoe UI", 16f * sc, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var measure = new Bitmap(1, 1))
        using (var mg = Graphics.FromImage(measure))
        {
            float pad = 12 * sc, bar = 6 * sc;
            var sz = mg.MeasureString(text, f);
            int W = (int)Math.Ceiling(sz.Width + 2 * pad + bar), H = (int)Math.Ceiling(sz.Height + 2 * pad * 0.7f);
            using (var bmp = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                using (var bg = new SolidBrush(Color.FromArgb(230, 14, 28, 70)))
                using (var ab = new SolidBrush(accent))
                using (var white = new SolidBrush(Color.White))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    g.FillRectangle(bg, 0, 0, W, H);
                    g.FillRectangle(ab, 0, 0, bar, H);
                    g.DrawString(text, f, white, bar + pad, pad * 0.7f);
                }
                // nad przyciskiem Kontynuuj, wysrodkowany na nim (nie zaslania samego przycisku)
                int px = Math.Max(0, over.X + (over.Width - W) / 2), py = Math.Max(0, over.Y - H - (int)(14 * sc));
                IntPtr old = DpiOn();
                try { label.SetBitmap(bmp, px, py); } finally { DpiOff(old); }
            }
        }
        tick.Start();
    }

    void Log(string text, bool ok)
    {
        gui.AddLog(DateTime.Now.ToString("HH:mm:ss") + (ok ? "  OK  " : "  !!  ") + text, ok ? Color.FromArgb(110, 220, 140) : Color.FromArgb(255, 190, 90));
    }

    delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public uint vk, scan, flags, time; public IntPtr extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    static IntPtr DpiOn() { try { return SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { return IntPtr.Zero; } }
    static void DpiOff(IntPtr old) { if (old == IntPtr.Zero) return; try { SetThreadDpiAwarenessContext(old); } catch { } }
}
