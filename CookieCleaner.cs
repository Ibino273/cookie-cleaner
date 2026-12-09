// CookieCleaner - cancella i cookie di Chrome ed Edge a intervalli regolari (default 24 ore).
// Doppio clic: si apre la finestra (impostazioni + log). Chiudendola resta attivo vicino all'orologio.
// Con l'opzione "Avvia con Windows" parte da solo all'accensione, nascosto (--background).
// Dati e log: %LOCALAPPDATA%\CookieCleaner\

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool createdNew;
        using (var mutex = new Mutex(true, @"Local\CookieCleanerMutex", out createdNew))
        {
            if (!createdNew)
            {
                // Già in esecuzione: chiede all'altra copia di mostrare la finestra.
                try { EventWaitHandle.OpenExisting(@"Local\CookieCleanerShow").Set(); } catch { }
                return;
            }
            bool background = args.Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(background));
            GC.KeepAlive(mutex);
        }
    }
}

class MainForm : Form
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppName = "CookieCleaner";

    readonly string dataDir, settingsPath, logPath;
    int intervalHours = 24;
    bool doChrome = true, doEdge = true;
    DateTime lastRun = DateTime.MinValue;

    bool allowShow;
    bool exiting;
    bool loading = true;
    bool balloonShown;

    CheckBox chkChrome, chkEdge, chkAutostart;
    NumericUpDown numHours;
    Label lblStatus;
    TextBox txtLog;
    NotifyIcon tray;
    System.Windows.Forms.Timer checkTimer, startTimer;
    EventWaitHandle showEvent;

    public MainForm(bool background)
    {
        allowShow = !background;

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        dataDir = Path.Combine(local, "CookieCleaner");
        Directory.CreateDirectory(dataDir);
        settingsPath = Path.Combine(dataDir, "impostazioni.txt");
        logPath = Path.Combine(dataDir, "log.txt");
        LoadSettings();

        Icon appIcon = MakeCookieIcon();
        BuildUi(appIcon);

        tray = new NotifyIcon { Icon = appIcon, Text = "Pulizia cookie", Visible = true };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Apri", null, (s, e) => ShowWindow());
        menu.Items.Add("Pulisci adesso", null, (s, e) => ManualClean());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Esci del tutto", null, (s, e) => ExitApp());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (s, e) => ShowWindow();

        // Se l'exe è stato spostato, aggiorna il percorso dell'autostart.
        if (IsAutostartOn()) SetAutostart(true);

        LoadLogTail();
        Log("Programma avviato" + (background ? " (all'avvio di Windows)" : ""));
        UpdateStatus();
        loading = false;

        // Controllo ogni 10 minuti; il primo dopo pochi secondi dall'avvio.
        checkTimer = new System.Windows.Forms.Timer { Interval = 10 * 60 * 1000 };
        checkTimer.Tick += (s, e) => AutoCheck();
        checkTimer.Start();
        startTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        startTimer.Tick += (s, e) => { startTimer.Stop(); AutoCheck(); };
        startTimer.Start();

        // Ascolta le richieste di "mostra finestra" da un secondo avvio dell'exe.
        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CookieCleanerShow");
        var t = new Thread(() =>
        {
            while (true)
            {
                showEvent.WaitOne();
                try { if (IsHandleCreated) BeginInvoke((Action)ShowWindow); } catch { }
            }
        }) { IsBackground = true };
        t.Start();
    }

    // ---------- Interfaccia ----------

    void BuildUi(Icon appIcon)
    {
        Text = "Pulizia cookie Chrome + Edge";
        Icon = appIcon;
        ClientSize = new Size(760, 680);
        MinimumSize = new Size(700, 600);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 11f);
        BackColor = Color.White;

        var title = new Label
        {
            Text = "PAPÀ NON SEI CAPACE",
            Font = new Font("Segoe UI Black", 40f, FontStyle.Bold),
            ForeColor = Color.FromArgb(220, 20, 60),
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(0, 8),
            Size = new Size(760, 90),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        var subtitle = new Label
        {
            Text = "...quindi i cookie li cancello io. Tu chiudi questa finestra e basta.",
            Font = new Font("Segoe UI", 13f, FontStyle.Italic),
            ForeColor = Color.DimGray,
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(0, 98),
            Size = new Size(760, 30),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };

        var grp = new GroupBox
        {
            Text = "Impostazioni",
            Location = new Point(20, 140),
            Size = new Size(720, 130),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        chkChrome = new CheckBox { Text = "Google Chrome", Checked = doChrome, Location = new Point(20, 32), AutoSize = true };
        chkEdge = new CheckBox { Text = "Microsoft Edge", Checked = doEdge, Location = new Point(200, 32), AutoSize = true };
        var lblEvery = new Label { Text = "Cancella ogni", Location = new Point(20, 76), AutoSize = true };
        numHours = new NumericUpDown { Minimum = 1, Maximum = 720, Value = intervalHours, Location = new Point(130, 73), Width = 70 };
        var lblHours = new Label { Text = "ore", Location = new Point(206, 76), AutoSize = true };
        chkAutostart = new CheckBox
        {
            Text = "Avvia con Windows",
            Checked = IsAutostartOn(),
            Location = new Point(400, 32),
            AutoSize = true,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold)
        };
        grp.Controls.AddRange(new Control[] { chkChrome, chkEdge, lblEvery, numHours, lblHours, chkAutostart });

        chkChrome.CheckedChanged += (s, e) => { doChrome = chkChrome.Checked; SaveSettings(); };
        chkEdge.CheckedChanged += (s, e) => { doEdge = chkEdge.Checked; SaveSettings(); };
        numHours.ValueChanged += (s, e) => { intervalHours = (int)numHours.Value; SaveSettings(); UpdateStatus(); };
        chkAutostart.CheckedChanged += (s, e) =>
        {
            if (loading) return;
            SetAutostart(chkAutostart.Checked);
            Log(chkAutostart.Checked ? "Autostart attivato" : "Autostart disattivato");
        };

        lblStatus = new Label
        {
            Location = new Point(20, 280),
            Size = new Size(720, 50),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };

        var btnClean = new Button
        {
            Text = "Pulisci adesso",
            Location = new Point(20, 335),
            Size = new Size(200, 44),
            Font = new Font("Segoe UI", 11f, FontStyle.Bold)
        };
        btnClean.Click += (s, e) => ManualClean();

        var btnHide = new Button
        {
            Text = "Chiudi (resta attivo)",
            Location = new Point(235, 335),
            Size = new Size(220, 44)
        };
        btnHide.Click += (s, e) => Hide();

        var note = new Label
        {
            Text = "Se Chrome o Edge sono aperti i cookie non si possono cancellare: ci riprovo da solo ogni 10 minuti.",
            ForeColor = Color.DimGray,
            Font = new Font("Segoe UI", 9.5f),
            Location = new Point(20, 388),
            Size = new Size(720, 22),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };

        var lblLog = new Label { Text = "Registro:", Location = new Point(20, 415), AutoSize = true };
        txtLog = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 9.5f),
            BackColor = Color.FromArgb(248, 248, 248),
            Location = new Point(20, 440),
            Size = new Size(720, 220),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };

        Controls.AddRange(new Control[] { title, subtitle, grp, lblStatus, btnClean, btnHide, note, lblLog, txtLog });
    }

    protected override void SetVisibleCore(bool value)
    {
        // In modalità background la finestra non compare finché non la si apre dall'icona.
        if (!allowShow)
        {
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    void ShowWindow()
    {
        allowShow = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            if (!balloonShown)
            {
                balloonShown = true;
                tray.ShowBalloonTip(4000, "Sono ancora qui",
                    "Continuo a cancellare i cookie in background. Mi trovi vicino all'orologio.", ToolTipIcon.Info);
            }
            return;
        }
        base.OnFormClosing(e);
    }

    void ExitApp()
    {
        var r = MessageBox.Show(this,
            "Se esci i cookie non verranno più cancellati fino al prossimo avvio.\nUscire davvero?",
            "Esci", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r != DialogResult.Yes) return;
        exiting = true;
        tray.Visible = false;
        Application.Exit();
    }

    void UpdateStatus()
    {
        if (lastRun == DateTime.MinValue)
        {
            lblStatus.Text = "Ultima pulizia: mai\nProssima pulizia: appena possibile";
        }
        else
        {
            DateTime next = lastRun.AddHours(intervalHours);
            lblStatus.Text = "Ultima pulizia: " + lastRun.ToString("dddd d MMMM, HH:mm", It) +
                             "\nProssima pulizia: " + (next <= DateTime.Now ? "appena possibile" : next.ToString("dddd d MMMM, HH:mm", It));
        }
    }

    static readonly CultureInfo It = new CultureInfo("it-IT");

    // ---------- Pulizia ----------

    void AutoCheck()
    {
        if (DateTime.Now - lastRun < TimeSpan.FromHours(intervalHours)) return;
        if (Clean())
        {
            Log("Pulizia automatica completata");
        }
        else
        {
            Log("Qualche browser è aperto: riprovo tra 10 minuti");
        }
    }

    void ManualClean()
    {
        if (Clean())
        {
            Log("Pulizia manuale completata");
            if (Visible) MessageBox.Show(this, "Fatto! Cookie cancellati.", "Pulizia cookie", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            Log("Pulizia manuale non completa: browser aperto");
            string msg = "Non ho potuto cancellare tutto: chiudi Chrome ed Edge (anche le icone vicino all'orologio) e riprova.";
            if (Visible) MessageBox.Show(this, msg, "Pulizia cookie", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else tray.ShowBalloonTip(4000, "Pulizia cookie", msg, ToolTipIcon.Warning);
        }
    }

    // Restituisce true se tutti i file dei cookie sono stati eliminati (o non c'erano).
    bool Clean()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var browsers = new List<KeyValuePair<string, string>>();
        if (doChrome) browsers.Add(new KeyValuePair<string, string>("Chrome", Path.Combine(local, @"Google\Chrome\User Data")));
        if (doEdge) browsers.Add(new KeyValuePair<string, string>("Edge", Path.Combine(local, @"Microsoft\Edge\User Data")));

        bool ok = true;
        int deleted = 0;
        foreach (var b in browsers)
        {
            if (!Directory.Exists(b.Value)) continue;
            foreach (string dir in Directory.GetDirectories(b.Value))
            {
                string name = Path.GetFileName(dir);
                if (name != "Default" && !name.StartsWith("Profile ") && name != "Guest Profile") continue;

                string[] files =
                {
                    Path.Combine(dir, @"Network\Cookies"),
                    Path.Combine(dir, @"Network\Cookies-journal"),
                    Path.Combine(dir, "Cookies"),          // versioni vecchie
                    Path.Combine(dir, "Cookies-journal"),
                };
                foreach (string f in files)
                {
                    if (!File.Exists(f)) continue;
                    try
                    {
                        File.Delete(f);
                        if (!f.EndsWith("-journal")) { deleted++; Log("[" + b.Key + "] cookie cancellati - profilo \"" + name + "\""); }
                    }
                    catch (Exception ex)
                    {
                        ok = false;
                        if (!f.EndsWith("-journal")) Log("[" + b.Key + "] bloccato (browser aperto?) - profilo \"" + name + "\": " + ex.GetType().Name);
                    }
                }
            }
        }

        if (ok)
        {
            if (deleted == 0) Log("Nessun cookie da cancellare");
            lastRun = DateTime.Now;
            SaveSettings();
        }
        UpdateStatus();
        return ok;
    }

    // ---------- Autostart ----------

    bool IsAutostartOn()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue(AppName) != null;
    }

    void SetAutostart(bool on)
    {
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(AppName, "\"" + Application.ExecutablePath + "\" --background");
                else k.DeleteValue(AppName, false);
            }
        }
        catch (Exception ex)
        {
            Log("Errore autostart: " + ex.Message);
        }
    }

    // ---------- Impostazioni e log ----------

    void LoadSettings()
    {
        if (!File.Exists(settingsPath)) return;
        foreach (string line in File.ReadAllLines(settingsPath))
        {
            int i = line.IndexOf('=');
            if (i < 0) continue;
            string key = line.Substring(0, i).Trim(), val = line.Substring(i + 1).Trim();
            int n; long ticks;
            switch (key)
            {
                case "ore": if (int.TryParse(val, out n) && n >= 1 && n <= 720) intervalHours = n; break;
                case "chrome": doChrome = val != "0"; break;
                case "edge": doEdge = val != "0"; break;
                case "ultima": if (long.TryParse(val, out ticks)) lastRun = new DateTime(ticks); break;
            }
        }
    }

    void SaveSettings()
    {
        try
        {
            File.WriteAllLines(settingsPath, new[]
            {
                "ore=" + intervalHours,
                "chrome=" + (doChrome ? "1" : "0"),
                "edge=" + (doEdge ? "1" : "0"),
                "ultima=" + lastRun.Ticks,
            });
        }
        catch { }
    }

    void LoadLogTail()
    {
        try
        {
            if (!File.Exists(logPath)) return;
            var lines = File.ReadAllLines(logPath);
            if (lines.Length > 1000) // tiene il file piccolo
            {
                lines = lines.Skip(lines.Length - 500).ToArray();
                File.WriteAllLines(logPath, lines);
            }
            txtLog.Text = string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - 200))) + Environment.NewLine;
        }
        catch { }
    }

    void Log(string msg)
    {
        string line = DateTime.Now.ToString("dd/MM/yyyy HH:mm") + "  " + msg;
        try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { }
        txtLog.AppendText(line + Environment.NewLine);
    }

    // ---------- Icona a forma di biscotto ----------

    static Icon MakeCookieIcon()
    {
        var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var b = new SolidBrush(Color.FromArgb(210, 150, 80))) g.FillEllipse(b, 1, 1, 30, 30);
            using (var p = new Pen(Color.FromArgb(140, 90, 40), 2)) g.DrawEllipse(p, 1, 1, 30, 30);
            using (var c = new SolidBrush(Color.FromArgb(80, 45, 20)))
            {
                g.FillEllipse(c, 8, 8, 5, 5);
                g.FillEllipse(c, 18, 7, 4, 4);
                g.FillEllipse(c, 20, 17, 5, 5);
                g.FillEllipse(c, 9, 19, 4, 4);
                g.FillEllipse(c, 14, 13, 4, 4);
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
