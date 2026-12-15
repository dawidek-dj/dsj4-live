// Okno programu "Deluxe Ski Jump 4 - Live": zamiast czarnej konsoli pokazuje stan, ostatni skok i linki do tablicy.
// Program DSJ4-Live.ps1 dziala w tle (bez okna), a okno czyta jego wyjscie: zwykle linie trafiaja do zakladki
// "Dziennik", a linie "@@STAN {json}" zmieniaja stan na zakladce "Na zywo".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class OknoGlowne : Form
{
    static readonly Color Navy = Color.FromArgb(16, 37, 94);
    static readonly Color NavyLight = Color.FromArgb(32, 64, 150);
    static readonly Color Bg = Color.FromArgb(238, 241, 246);
    static readonly Color Live = Color.FromArgb(226, 38, 52);
    static readonly Color Ok = Color.FromArgb(30, 150, 80);
    static readonly Color Warn = Color.FromArgb(200, 120, 0);

    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    public Func<string> MyLink = () => "";
    public Func<string> FriendLink = () => "";
    public bool IsAdmin;
    public Action Restart;
    public Action<Panel> FillSettings;   // buduje formularz ustawien w zakladce
    public Action<Dictionary<string, object>> Stan;   // nakladka na ekran gry i blokada Kontynuuj dostaja ten sam stan
    public Action PsStopped;                           // program w tle sie zatrzymal (blokada Kontynuuj sie zdejmuje)
    TabControl tabs; TabPage tSet; Panel setPanel;

    Label statusBig, statusSub, verLbl, connLbl, nickLbl;
    Panel statusDot;
    Label jDist, jHill, jTotal, jPlace, jGate, jWind, jWhen;
    RichTextBox log;
    Button bOpen, bMy, bFriend, bSettings, bRestart;
    Process ps;
    DateTime lastOk = DateTime.MinValue;

    public OknoGlowne(string appName, string ver, Icon icon)
    {
        Text = appName;
        if (icon != null) Icon = icon;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Bg;
        ClientSize = new Size(620, 560);
        MinimumSize = new Size(560, 520);
        StartPosition = FormStartPosition.CenterScreen;

        // pasek u gory
        var top = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Navy };
        var title = new Label { Text = appName.ToUpperInvariant(), ForeColor = Color.White, Font = new Font("Segoe UI", 13f, FontStyle.Bold), AutoSize = true, Left = 18, Top = 10, BackColor = Color.Transparent };
        verLbl = new Label { Text = "wersja " + ver, ForeColor = Color.FromArgb(180, 195, 230), AutoSize = true, Left = 20, Top = 38, BackColor = Color.Transparent };
        var liveDot = new Panel { Width = 12, Height = 12, BackColor = Live, Top = 26, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var liveLbl = new Label { Text = "NA ŻYWO", ForeColor = Color.White, Font = new Font("Segoe UI", 9f, FontStyle.Bold), AutoSize = true, Top = 23, Anchor = AnchorStyles.Top | AnchorStyles.Right, BackColor = Color.Transparent };
        top.Controls.AddRange(new Control[] { title, verLbl, liveDot, liveLbl });
        top.Resize += (s, e) => { liveLbl.Left = top.Width - liveLbl.Width - 18; liveDot.Left = liveLbl.Left - 18; };
        MakeRound(liveDot);

        tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 5) };
        var tLive = new TabPage("Na żywo") { BackColor = Bg, Padding = new Padding(14) };
        var tLog = new TabPage("Dziennik") { BackColor = Bg, Padding = new Padding(8) };
        tSet = new TabPage("Ustawienia") { BackColor = Bg };
        setPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Bg };
        tSet.Controls.Add(setPanel);
        tabs.TabPages.Add(tLive); tabs.TabPages.Add(tSet); tabs.TabPages.Add(tLog);
        // za kazdym wejsciem czytamy plik od nowa (mogl go zmienic Setup)
        tabs.SelectedIndexChanged += (s, e) => { if (tabs.SelectedTab == tSet) ReloadSettings(); };

        // karta stanu
        var cState = Card(tLive, 14, 12, 110);
        statusDot = new Panel { Left = 16, Top = 22, Width = 14, Height = 14, BackColor = Color.Gray };
        MakeRound(statusDot);
        statusBig = new Label { Left = 38, Top = 12, AutoSize = true, Font = new Font("Segoe UI", 16f, FontStyle.Bold), ForeColor = Navy, Text = "Uruchamiam…" };
        statusSub = new Label { Left = 40, Top = 48, Width = 520, Height = 22, ForeColor = Color.DimGray, Text = "", Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        nickLbl = new Label { Left = 40, Top = 74, Width = 520, Height = 22, ForeColor = Color.DimGray, Text = "", Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        cState.Controls.AddRange(new Control[] { statusDot, statusBig, statusSub, nickLbl });

        // karta ostatniego skoku
        var cJump = Card(tLive, 14, 134, 170);
        cJump.Controls.Add(new Label { Text = "OSTATNI SKOK", Left = 16, Top = 10, AutoSize = true, ForeColor = Color.Gray, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) });
        jWhen = new Label { Left = 300, Top = 10, Width = 250, TextAlign = ContentAlignment.TopRight, ForeColor = Color.Gray };
        cJump.Resize += (s, e) => jWhen.Left = cJump.Width - jWhen.Width - 16;
        jDist = new Label { Left = 14, Top = 30, AutoSize = true, Font = new Font("Segoe UI", 30f, FontStyle.Bold), ForeColor = Navy, Text = "–" };
        jHill = new Label { Left = 18, Top = 84, Width = 300, Height = 20, ForeColor = Color.DimGray, Text = "Jeszcze bez skoku w tej sesji" };
        cJump.Controls.AddRange(new Control[] { jWhen, jDist, jHill });
        jTotal = Stat(cJump, "Nota", 18, 112);
        jPlace = Stat(cJump, "Miejsce", 150, 112);
        jGate = Stat(cJump, "Belka", 282, 112);
        jWind = Stat(cJump, "Wiatr", 414, 112);

        // karta tablicy
        var cBoard = Card(tLive, 14, 316, 110);
        cBoard.Controls.Add(new Label { Text = "TABLICA WYNIKÓW", Left = 16, Top = 10, AutoSize = true, ForeColor = Color.Gray, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) });
        connLbl = new Label { Left = 200, Top = 10, Width = 350, TextAlign = ContentAlignment.TopRight, ForeColor = Color.Gray, Text = "" };
        cBoard.Resize += (s, e) => connLbl.Left = cBoard.Width - connLbl.Width - 16;
        cBoard.Controls.Add(connLbl);
        bOpen = Btn(cBoard, "Otwórz tablicę", 16, 36, true);
        bMy = Btn(cBoard, "Kopiuj mój link", 156, 36, false);
        bFriend = Btn(cBoard, "Kopiuj link dla kolegi", 296, 36, false); bFriend.Width = 160;
        bSettings = Btn(cBoard, "Ustawienia", 16, 72, false);
        bRestart = Btn(cBoard, "Uruchom ponownie", 156, 72, false);
        bOpen.Click += (s, e) => { try { Process.Start(MyLink()); } catch { } };
        bMy.Click += (s, e) => Copy(MyLink(), "Skopiowano Twój prywatny link. Nie wysyłaj go nikomu.");
        bFriend.Click += (s, e) => Copy(FriendLink(), "Skopiowano link dla kolegi (bez Twojego klucza).");
        bSettings.Click += (s, e) => tabs.SelectedTab = tSet;
        bRestart.Click += (s, e) => { if (Restart != null) Restart(); };

        var foot = new Label { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Gray,
            Text = "Zostaw to okno otwarte w trakcie gry (możesz je zminimalizować)." };

        log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.FromArgb(20, 24, 33), ForeColor = Color.Gainsboro, Font = new Font("Consolas", 9f), BorderStyle = BorderStyle.None, DetectUrls = false };
        tLog.Controls.Add(log);

        Controls.Add(tabs);
        Controls.Add(foot);
        Controls.Add(top);
        FormClosing += (s, e) => StopPs();
    }

    static void MakeRound(Control c)
    {
        var gp = new System.Drawing.Drawing2D.GraphicsPath(); gp.AddEllipse(0, 0, c.Width, c.Height); c.Region = new Region(gp);
    }

    Panel Card(Control parent, int x, int y, int h)
    {
        var p = new Panel { Left = x, Top = y, Height = h, Width = parent.ClientSize.Width - 2 * x, BackColor = Color.White, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        parent.Controls.Add(p); return p;
    }

    Label Stat(Panel card, string name, int x, int y)
    {
        card.Controls.Add(new Label { Text = name.ToUpperInvariant(), Left = x, Top = y, AutoSize = true, ForeColor = Color.Gray, Font = new Font("Segoe UI", 8f, FontStyle.Bold) });
        var v = new Label { Text = "–", Left = x, Top = y + 16, Width = 128, Height = 26, Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = Color.FromArgb(30, 30, 30) };
        card.Controls.Add(v); return v;
    }

    Button Btn(Panel card, string text, int x, int y, bool primary)
    {
        var b = new Button { Text = text, Left = x, Top = y, Width = 132, Height = 30, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderColor = NavyLight;
        if (primary) { b.BackColor = NavyLight; b.ForeColor = Color.White; } else { b.BackColor = Color.White; b.ForeColor = Navy; }
        card.Controls.Add(b); return b;
    }

    void Copy(string text, string msg)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); } catch { }
    }

    void ReloadSettings()
    {
        setPanel.SuspendLayout();
        foreach (Control c in setPanel.Controls.Cast<Control>().ToArray()) c.Dispose();
        setPanel.Controls.Clear();
        setPanel.AutoScrollPosition = new Point(0, 0);
        if (FillSettings != null) FillSettings(setPanel);
        setPanel.ResumeLayout();
    }

    public void SetAdmin(bool admin) { IsAdmin = admin; bFriend.Visible = admin; }

    // ---------------------------------------------------------------- dziennik (watek bezpieczny)
    public void AddLog(string line, Color color)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke((Action)(() => AddLog(line, color))); } catch { } return; }
        if (log.TextLength > 200000) { log.Select(0, 50000); log.SelectedText = ""; }
        log.SelectionStart = log.TextLength; log.SelectionLength = 0;
        log.SelectionColor = color;
        log.AppendText(line + "\n");
        log.ScrollToCaret();
    }

    public void SetStatus(string big, string sub, Color dot)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke((Action)(() => SetStatus(big, sub, dot))); } catch { } return; }
        statusBig.Text = big; if (sub != null) statusSub.Text = sub; statusDot.BackColor = dot;
    }

    public void SetNick(string text)
    {
        if (InvokeRequired) { try { BeginInvoke((Action)(() => SetNick(text))); } catch { } return; }
        nickLbl.Text = text;
    }

    // wersja programu w pasku u gory (z instalacja.json, po aktualizacji z wersja.json, a na koniec z "pv" programu)
    public void SetVersion(string v)
    {
        if (string.IsNullOrEmpty(v)) return;
        if (InvokeRequired) { try { BeginInvoke((Action)(() => SetVersion(v))); } catch { } return; }
        verLbl.Text = "wersja " + v;
    }

    // ---------------------------------------------------------------- program w tle
    public void StartPs(ProcessStartInfo psi)
    {
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.RedirectStandardInput = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        psi.EnvironmentVariables["DSJ4_GUI"] = "1";
        ps = new Process { StartInfo = psi, EnableRaisingEvents = true };
        ps.OutputDataReceived += (s, e) => { if (e.Data != null) OnLine(e.Data); };
        ps.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) AddLog(e.Data, Color.FromArgb(255, 120, 120)); };
        ps.Exited += (s, e) =>
        {
            AddLog("— program zatrzymany —", Color.Gray);
            if (PsStopped != null) try { PsStopped(); } catch { }
            SetStatus("Program zatrzymany", "Kliknij „Uruchom ponownie” albo zamknij okno.", Color.Gray);
        };
        ps.Start();
        try { ps.StandardInput.Close(); } catch { }     // gdyby skrypt o cos zapytal, nie zawiesi sie
        ps.BeginOutputReadLine();
        ps.BeginErrorReadLine();
        SetStatus("Uruchamiam program…", "", Warn);
    }

    public void StopPs()
    {
        try { if (ps != null && !ps.HasExited) ps.Kill(); } catch { }
    }

    void OnLine(string line)
    {
        if (line.StartsWith("@@STAN "))
        {
            Dictionary<string, object> d = null;
            try { d = json.DeserializeObject(line.Substring(7)) as Dictionary<string, object>; } catch { }
            if (d != null) { if (InvokeRequired) { try { BeginInvoke((Action)(() => OnState(d))); } catch { } } else OnState(d); }
            return;
        }
        Color c = Color.Gainsboro;
        if (line.Contains("  OK  ")) { c = Color.FromArgb(110, 220, 140); lastOk = DateTime.Now; SetConn(); }
        else if (line.Contains("  !!  ")) c = Color.FromArgb(255, 190, 90);
        else if (line.StartsWith(" ===") || line.StartsWith("===")) c = Color.FromArgb(120, 190, 255);
        AddLog(line, c);
    }

    void SetConn()
    {
        if (InvokeRequired) { try { BeginInvoke((Action)SetConn); } catch { } return; }
        connLbl.ForeColor = Ok;
        connLbl.Text = "● ostatnio wysłano o " + lastOk.ToString("HH:mm:ss");
    }

    static string S(Dictionary<string, object> d, string k)
    {
        object v; if (d == null || !d.TryGetValue(k, out v) || v == null) return "";
        if (v is decimal || v is double || v is float) return Convert.ToDouble(v).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
        return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
    }

    static string Signed(Dictionary<string, object> d, string k)
    {
        object v; if (d == null || !d.TryGetValue(k, out v) || v == null) return "";
        double x = Convert.ToDouble(v);
        return (x > 0 ? "+" : "") + x.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
    }

    void OnState(Dictionary<string, object> d)
    {
        if (Stan != null) try { Stan(d); } catch { }
        string t = S(d, "t");
        if (t == "state" && S(d, "st") == "wyniki") return;   // ekran wynikow gry: tylko dla nakladki
        if (t == "blokada") return;                           // blokada Kontynuuj: tylko dla okna blokady
        if (t == "zapis")
        {
            if (S(d, "ok").ToLowerInvariant() != "true") SetStatus("Nie wysłano na tablicę", "Sprawdź internet. Szczegóły w zakładce Dziennik.", Warn);
            else if (S(d, "co") == "skok") SetStatus("Po skoku", S(d, "dist") + " m   ·   nota " + S(d, "total") + "   ·   zapisano na tablicy", Ok);
            return;
        }
        if (t == "hello")
        {
            SetStatus("Gotowy, czekam na grę", "Włącz Deluxe Ski Jump 4. Wyniki polecą na tablicę same.", Ok);
            SetVersion(S(d, "pv"));
            SetNick("Gracz: " + S(d, "nick") + "   ·   pokój: " + S(d, "pokoj") + "   ·   program " + S(d, "pv"));
        }
        else if (t == "state")
        {
            string st = S(d, "st"), hill = S(d, "hill");
            var x = d.ContainsKey("x") ? d["x"] as Dictionary<string, object> : null;
            if (st == "menu") SetStatus("W menu gry", hill != "" ? "Następny konkurs: " + hill : (S(x, "scr") == "glowne" ? "Menu główne" : "Przed konkursem"), Color.FromArgb(90, 120, 200));
            else if (st == "zawody") SetStatus("W zawodach", (hill != "" ? hill + "   ·   " : "") + "skaczą inni, czekam na Twój skok", Color.FromArgb(90, 120, 200));
            else if (st == "belka")
            {
                string sub = hill;
                if (S(x, "gate") != "") sub += "   ·   belka " + S(x, "gate");
                if (S(x, "wind_ms") != "") sub += "   ·   wiatr " + S(x, "wind_ms") + " m/s";
                SetStatus("Na belce", sub, Warn);
            }
            else SetStatus(st, hill, Color.Gray);
        }
        else if (t == "hill")
        {
            string sub = S(d, "hill"); if (S(d, "hs") != "") sub += " HS" + S(d, "hs");
            SetStatus("Następne zawody", sub, Color.FromArgb(90, 120, 200));
        }
        else if (t == "run")
        {
            string dir = S(d, "wind_dir") == "head" ? "pod narty" : S(d, "wind_dir") == "tail" ? "w plecy" : "";
            string sub = S(d, "hill");
            if (S(d, "gate") != "") sub += "   ·   belka " + S(d, "gate");
            if (S(d, "wind_ms") != "") sub += "   ·   wiatr " + S(d, "wind_ms") + " m/s " + dir;
            SetStatus("W locie!", sub, Live);
        }
        else if (t == "jump")
        {
            bool fall = S(d, "fall").ToLowerInvariant() == "true";
            jDist.Text = S(d, "dist") + " m" + (fall ? " *" : "");
            jDist.ForeColor = fall ? Live : Navy;
            jHill.Text = S(d, "hill") + (fall ? "   ·   UPADEK" : "");
            jTotal.Text = S(d, "total") == "" ? "–" : S(d, "total");
            jPlace.Text = S(d, "place") == "" ? "–" : S(d, "place") + ".";
            string g = S(d, "gate"); string gp = Signed(d, "gate_pts");
            jGate.Text = g == "" ? "–" : g + (gp != "" ? "  (" + gp + ")" : "");
            string wp = Signed(d, "wind_pts");
            jWind.Text = wp == "" ? "–" : wp + " pkt";
            jWhen.Text = "o " + DateTime.Now.ToString("HH:mm");
            SetStatus("Po skoku", S(d, "dist") + " m   ·   nota " + S(d, "total") + "   ·   wysyłam na tablicę", Ok);
        }
    }
}
