// Brilho - controlador de brilho para varios monitores (Windows)
// Monitores com DDC/CI: muda o brilho real. Sem DDC/CI: escurece com camada preta transparente.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Nat {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PM { public IntPtr h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string d; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MIEX {
        public int cb; public RECT mon; public RECT work; public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dev;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DD {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string str;
        public int flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string key;
    }
    public delegate bool EnumProc(IntPtr hMon, IntPtr hdc, IntPtr r, IntPtr p);
    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, EnumProc cb, IntPtr d);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr h, ref MIEX mi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplayDevices(string dev, uint i, ref DD dd, uint f);
    [DllImport("dxva2.dll")] public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h, out uint n);
    [DllImport("dxva2.dll")] public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h, uint n, [Out] PM[] a);
    [DllImport("dxva2.dll")] public static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
    [DllImport("dxva2.dll")] public static extern bool SetMonitorBrightness(IntPtr h, uint v);
    [DllImport("dxva2.dll")] public static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint cur, out uint max);
    [DllImport("dxva2.dll")] public static extern bool SetVCPFeature(IntPtr h, byte code, uint v);
    [DllImport("dxva2.dll")] public static extern bool DestroyPhysicalMonitor(IntPtr h);

    public static bool TemDdc(IntPtr h) {
        for (int t = 0; t < 3; t++) {
            uint a, b, c;
            if (GetMonitorBrightness(h, out a, out b, out c) && c > a) return true;
            uint cu, ma;
            if (GetVCPFeatureAndVCPFeatureReply(h, 0x10, IntPtr.Zero, out cu, out ma) && ma > 0) return true;
            Thread.Sleep(60);
        }
        return false;
    }

    public static bool SetDdc(IntPtr h, int p) {
        for (int t = 0; t < 2; t++) {
            uint a, b, c;
            if (GetMonitorBrightness(h, out a, out b, out c) && c > a) {
                if (SetMonitorBrightness(h, (uint)(a + (c - a) * p / 100.0))) return true;
            }
            uint cu, ma;
            if (GetVCPFeatureAndVCPFeatureReply(h, 0x10, IntPtr.Zero, out cu, out ma) && ma > 0) {
                if (SetVCPFeature(h, 0x10, (uint)(ma * p / 100.0))) return true;
            }
            Thread.Sleep(60);
        }
        return false;
    }
}

class Camada : Form {
    public Camada(Rectangle r) {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual; BackColor = Color.Black; Bounds = r; Opacity = 0;
    }
    protected override CreateParams CreateParams {
        get {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x20 | 0x80000 | 0x80 | 0x8000000 | 0x8; // TRANSPARENT|LAYERED|TOOLWINDOW|NOACTIVATE|TOPMOST
            return cp;
        }
    }
    protected override bool ShowWithoutActivation { get { return true; } }
}

class Mon {
    public Rectangle R;
    public string Dev = "";
    public string Nome = "Monitor";
    public List<IntPtr> Fis = new List<IntPtr>();
    public bool Ddc;
    public int Nivel = 100;
    public int Pedido = -1;
    public Camada C;
    public TrackBar Tb;
    public Label Lb;
}

class App : Form {
    // ===== CONFIGURACAO do modo automatico =====
    const int BRILHO_DIA = 100, BRILHO_NOITE = 15;
    const double AMANHECER_INI = 6.0, AMANHECER_FIM = 8.0, ANOITECER_INI = 17.5, ANOITECER_FIM = 19.5;
    const double ESCURO_MAX_CAMADA = 0.85; // escuridao da camada preta no brilho 0 (monitor sem DDC)
    const double ESCURO_EXTRA_MAX = 0.92;  // escuridao maxima no "extra escuro" (-100%)
    // ===========================================

    static readonly Color Fundo = Color.FromArgb(32, 32, 32);
    static readonly Color Botao = Color.FromArgb(55, 55, 55);
    static readonly Color Destaque = Color.FromArgb(0, 120, 212);

    List<Mon> mons = new List<Mon>();
    readonly object lk = new object();
    AutoResetEvent ev = new AutoResetEvent(false);
    bool auto = true, sair = false, mudandoUI = false;
    Dictionary<string, int> niveisSalvos = new Dictionary<string, int>();
    string estadoArq;
    bool primeiraVez;

    Label lblModo, lblTodos;
    TrackBar tbTodos;
    Panel pnl;
    Button bEsc, b0, bAuto, b100, bSair;
    CheckBox chkIni;
    NotifyIcon tray;
    System.Windows.Forms.Timer tAuto;

    public App(bool minimizado) {
        Text = "Brilho";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Fundo; ForeColor = Color.White;
        Font = new Font("Segoe UI", 10f);
        ClientSize = new Size(360, 300);
        if (minimizado) WindowState = FormWindowState.Minimized;

        string pastaDados = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BrilhoControlador");
        Directory.CreateDirectory(pastaDados);
        estadoArq = Path.Combine(pastaDados, "estado.txt");
        CarregaEstado();

        lblModo = new Label(); lblModo.Left = 15; lblModo.Top = 12; lblModo.Width = 330; lblModo.Height = 26;
        lblModo.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        Controls.Add(lblModo);

        bEsc = NovoBotao("Escuro máx.", 15, 45); bEsc.Click += delegate { FixoTodos(-100); };
        b0 = NovoBotao("Brilho 0", 99, 45); b0.Click += delegate { FixoTodos(0); };
        bAuto = NovoBotao("Auto", 183, 45); bAuto.Click += delegate { auto = true; AplicaAuto(); };
        b100 = NovoBotao("100%", 267, 45); b100.Click += delegate { FixoTodos(100); };
        foreach (Button bb in new Button[] { bEsc, b0, bAuto, b100 }) bb.Width = 78;

        lblTodos = new Label(); lblTodos.Left = 15; lblTodos.Top = 95; lblTodos.Width = 330; lblTodos.Height = 22;
        lblTodos.Text = "Todos os monitores";
        Controls.Add(lblTodos);
        tbTodos = NovaBarra(15, 117);
        tbTodos.Scroll += delegate { if (!mudandoUI) FixoTodos(tbTodos.Value); };
        Controls.Add(tbTodos);

        pnl = new Panel(); pnl.Left = 0; pnl.Top = 172; pnl.Width = 360; pnl.BackColor = Fundo;
        Controls.Add(pnl);

        chkIni = new CheckBox(); chkIni.Text = "Iniciar com o Windows"; chkIni.Left = 15; chkIni.Width = 200; chkIni.Height = 26;
        chkIni.Checked = IniciaComWindows();
        chkIni.CheckedChanged += delegate { DefineInicio(chkIni.Checked); };
        Controls.Add(chkIni);

        bSair = NovoBotao("Sair", 241, 0); bSair.Height = 30; bSair.Width = 104;
        bSair.Click += delegate { Sair(); };

        tray = new NotifyIcon();
        tray.Icon = Icon; tray.Text = "Brilho"; tray.Visible = true;
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("Abrir", null, delegate { Mostra(); });
        menu.Items.Add("Escuro máximo", null, delegate { FixoTodos(-100); });
        menu.Items.Add("Brilho 0", null, delegate { FixoTodos(0); });
        menu.Items.Add("Automático", null, delegate { auto = true; AplicaAuto(); });
        menu.Items.Add("100%", null, delegate { FixoTodos(100); });
        menu.Items.Add("-");
        menu.Items.Add("Sair", null, delegate { Sair(); });
        tray.ContextMenuStrip = menu;
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Mostra(); };

        FechaVersaoAntiga();
        if (primeiraVez) { DefineInicio(true); chkIni.Checked = true; }

        Thread w = new Thread(Trabalhador); w.IsBackground = true; w.Start();

        Enumera();
        if (auto) AplicaAuto();
        else { foreach (Mon m in mons) Aplica(m, m.Nivel); AtualizaUI(); }

        tAuto = new System.Windows.Forms.Timer(); tAuto.Interval = 60000;
        tAuto.Tick += delegate { if (auto) AplicaAuto(); else ReenviaDdc(); };
        tAuto.Start();

        SystemEvents.DisplaySettingsChanged += AoMudarTela;
        Posiciona();
    }

    Button NovoBotao(string t, int x, int y) {
        Button b = new Button();
        b.Text = t; b.Left = x; b.Top = y; b.Width = 104; b.Height = 38;
        b.FlatStyle = FlatStyle.Flat; b.BackColor = Botao; b.ForeColor = Color.White;
        b.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 80);
        Controls.Add(b);
        return b;
    }

    TrackBar NovaBarra(int x, int y) {
        TrackBar t = new TrackBar();
        t.Left = x; t.Top = y; t.Width = 330; t.Minimum = -100; t.Maximum = 100;
        t.TickFrequency = 10; t.SmallChange = 5; t.LargeChange = 10; t.BackColor = Fundo;
        return t;
    }

    // ---------- monitores ----------
    void Enumera() {
        Dictionary<string, int> antigos = new Dictionary<string, int>();
        foreach (Mon m in mons) antigos[m.Dev] = m.Nivel;
        Dictionary<string, string> nomesWmi = NomesWmi();
        List<Mon> novos = new List<Mon>();

        lock (lk) {
            foreach (Mon m in mons) { foreach (IntPtr h in m.Fis) Nat.DestroyPhysicalMonitor(h); }
            Nat.EnumProc cb = delegate(IntPtr hm, IntPtr a, IntPtr b, IntPtr c) {
                Mon m = new Mon();
                Nat.MIEX mi = new Nat.MIEX(); mi.cb = Marshal.SizeOf(typeof(Nat.MIEX));
                Nat.GetMonitorInfo(hm, ref mi);
                m.R = new Rectangle(mi.mon.L, mi.mon.T, mi.mon.R - mi.mon.L, mi.mon.B - mi.mon.T);
                m.Dev = mi.dev ?? "";
                Nat.DD dd = new Nat.DD(); dd.cb = Marshal.SizeOf(typeof(Nat.DD));
                if (Nat.EnumDisplayDevices(m.Dev, 0, ref dd, 0) && dd.id != null) {
                    string[] partes = dd.id.Split('\\');
                    string n;
                    if (partes.Length > 1 && nomesWmi.TryGetValue(partes[1], out n)) m.Nome = n;
                }
                uint qtd;
                if (Nat.GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out qtd) && qtd > 0) {
                    Nat.PM[] arr = new Nat.PM[qtd];
                    if (Nat.GetPhysicalMonitorsFromHMONITOR(hm, qtd, arr)) {
                        foreach (Nat.PM p in arr) { m.Fis.Add(p.h); if (Nat.TemDdc(p.h)) m.Ddc = true; }
                    }
                }
                novos.Add(m);
                return true;
            };
            Nat.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            novos.Sort(delegate(Mon x, Mon y) { return x.R.X.CompareTo(y.R.X); });

            foreach (Mon m in mons) FechaCamada(m);
            mons = novos;
        }

        for (int i = 0; i < mons.Count; i++) {
            Mon m = mons[i];
            int v;
            if (antigos.TryGetValue(m.Dev, out v)) m.Nivel = v;
            else if (niveisSalvos.TryGetValue(m.Dev, out v)) m.Nivel = v;
            if (mons.Count > 1) m.Nome = (i == 0 ? "Esquerda" : (i == mons.Count - 1 ? "Direita" : "Meio " + i)) + " - " + m.Nome;
        }
        MontaLinhas();
    }

    static Dictionary<string, string> NomesWmi() {
        Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID")) {
                foreach (ManagementObject o in s.Get()) {
                    string inst = o["InstanceName"] as string;
                    ushort[] arr = o["UserFriendlyName"] as ushort[];
                    string n = "";
                    if (arr != null) foreach (ushort u in arr) { if (u == 0) break; n += (char)u; }
                    if (inst == null) continue;
                    string[] partes = inst.Split('\\');
                    if (partes.Length > 1 && n.Trim() != "") d[partes[1]] = n.Trim();
                }
            }
        } catch { }
        return d;
    }

    void MontaLinhas() {
        pnl.SuspendLayout();
        pnl.Controls.Clear();
        int y = 0;
        foreach (Mon m in mons) {
            Mon mm = m;
            Label lb = new Label(); lb.Left = 15; lb.Top = y; lb.Width = 330; lb.Height = 22; lb.ForeColor = Color.Gainsboro;
            TrackBar tb = NovaBarra(15, y + 22);
            tb.Scroll += delegate {
                if (mudandoUI) return;
                auto = false; Aplica(mm, tb.Value); AtualizaUI(); Salva();
            };
            pnl.Controls.Add(lb); pnl.Controls.Add(tb);
            m.Lb = lb; m.Tb = tb;
            y += 75;
        }
        pnl.Height = y;
        pnl.ResumeLayout();
        bool varios = mons.Count > 1;
        lblTodos.Visible = varios; tbTodos.Visible = varios;
        pnl.Top = varios ? 172 : 95;
        chkIni.Top = pnl.Bottom + 6;
        bSair.Top = pnl.Bottom + 4;
        ClientSize = new Size(360, bSair.Bottom + 12);
        Posiciona();
    }

    void Posiciona() {
        if (WindowState != FormWindowState.Normal) return;
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
    }

    // ---------- aplicar brilho ----------
    void Aplica(Mon m, int p) {
        // -100..-1 = extra escuro (brilho minimo + camada preta); 0..100 = brilho normal
        p = Math.Max(-100, Math.Min(100, p));
        m.Nivel = p;
        if (m.Ddc) {
            lock (lk) m.Pedido = Math.Max(0, p);
            ev.Set();
            if (p < 0) DefineOpacidade(m, ESCURO_EXTRA_MAX * (-p) / 100.0);
            else FechaCamada(m);
        } else {
            if (p >= 100) FechaCamada(m);
            else if (p >= 0) DefineOpacidade(m, ESCURO_MAX_CAMADA * (100 - p) / 100.0);
            else DefineOpacidade(m, ESCURO_MAX_CAMADA + (ESCURO_EXTRA_MAX - ESCURO_MAX_CAMADA) * (-p) / 100.0);
        }
    }

    void ReenviaDdc() {
        foreach (Mon m in mons) if (m.Ddc) { lock (lk) m.Pedido = Math.Max(0, m.Nivel); }
        ev.Set();
    }

    void Trabalhador() {
        while (true) {
            ev.WaitOne();
            lock (lk) {
                foreach (Mon m in mons) {
                    int p = m.Pedido; m.Pedido = -1;
                    if (p < 0 || !m.Ddc) continue;
                    foreach (IntPtr h in m.Fis) Nat.SetDdc(h, p);
                }
            }
        }
    }

    void DefineOpacidade(Mon m, double op) {
        if (op <= 0.001) { FechaCamada(m); return; }
        if (m.C == null || m.C.IsDisposed) { m.C = new Camada(m.R); m.C.Show(); }
        m.C.Opacity = Math.Round(op, 3);
        m.C.TopMost = true;
    }

    static string Texto(int n) { return n < 0 ? "extra escuro " + (-n) + "%" : n + "%"; }

    void FechaCamada(Mon m) {
        if (m.C != null) { try { m.C.Close(); m.C.Dispose(); } catch { } m.C = null; }
    }

    void FixoTodos(int p) {
        auto = false;
        foreach (Mon m in mons) Aplica(m, p);
        AtualizaUI(); Salva();
    }

    int Alvo() {
        double h = DateTime.Now.Hour + DateTime.Now.Minute / 60.0;
        if (h < AMANHECER_INI || h >= ANOITECER_FIM) return BRILHO_NOITE;
        if (h >= AMANHECER_FIM && h < ANOITECER_INI) return BRILHO_DIA;
        double t = h < AMANHECER_FIM
            ? (h - AMANHECER_INI) / (AMANHECER_FIM - AMANHECER_INI)
            : 1 - (h - ANOITECER_INI) / (ANOITECER_FIM - ANOITECER_INI);
        return (int)(BRILHO_NOITE + (BRILHO_DIA - BRILHO_NOITE) * t);
    }

    void AplicaAuto() {
        int p = Alvo();
        foreach (Mon m in mons) Aplica(m, p);
        AtualizaUI(); Salva();
    }

    void AtualizaUI() {
        mudandoUI = true;
        bAuto.BackColor = auto ? Destaque : Botao;
        if (mons.Count > 0) {
            int soma = 0; foreach (Mon m in mons) soma += m.Nivel;
            tbTodos.Value = soma / mons.Count;
            lblTodos.Text = "Todos os monitores: " + Texto(tbTodos.Value);
        }
        lblModo.Text = auto ? "Automático (" + Alvo() + "%)" : "Manual: " + Texto(tbTodos.Value);
        foreach (Mon m in mons) {
            if (m.Tb == null) continue;
            m.Tb.Value = m.Nivel;
            m.Lb.Text = m.Nome + (m.Ddc ? "" : " (camada)") + ": " + Texto(m.Nivel);
        }
        tray.Text = ("Brilho: " + lblModo.Text);
        mudandoUI = false;
    }

    void AoMudarTela(object s, EventArgs e) {
        try {
            BeginInvoke(new Action(delegate {
                Enumera();
                if (auto) AplicaAuto();
                else { foreach (Mon m in mons) Aplica(m, m.Nivel); AtualizaUI(); }
            }));
        } catch { }
    }

    // ---------- estado / inicializacao ----------
    void CarregaEstado() {
        primeiraVez = !File.Exists(estadoArq);
        if (primeiraVez) return;
        try {
            string[] linhas = File.ReadAllLines(estadoArq);
            if (linhas.Length > 0) auto = linhas[0].Trim() != "fixo";
            for (int i = 1; i < linhas.Length; i++) {
                int k = linhas[i].LastIndexOf('=');
                int v;
                if (k > 0 && int.TryParse(linhas[i].Substring(k + 1), out v)) niveisSalvos[linhas[i].Substring(0, k)] = v;
            }
        } catch { }
    }

    void Salva() {
        try {
            List<string> l = new List<string>();
            l.Add(auto ? "auto" : "fixo");
            foreach (Mon m in mons) l.Add(m.Dev + "=" + m.Nivel);
            File.WriteAllLines(estadoArq, l.ToArray());
        } catch { }
    }

    const string CHAVE_RUN = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static bool IniciaComWindows() {
        try {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(CHAVE_RUN)) return k != null && k.GetValue("BrilhoControlador") != null;
        } catch { return false; }
    }

    static void DefineInicio(bool ligar) {
        try {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(CHAVE_RUN, true)) {
                if (ligar) k.SetValue("BrilhoControlador", "\"" + Application.ExecutablePath + "\" /min");
                else if (k.GetValue("BrilhoControlador") != null) k.DeleteValue("BrilhoControlador");
            }
        } catch { }
    }

    static void FechaVersaoAntiga() {
        // fecha o BrilhoAuto antigo (script PowerShell) e tira ele da inicializacao
        try {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='powershell.exe'")) {
                foreach (ManagementObject o in s.Get()) {
                    string c = o["CommandLine"] as string;
                    if (c != null && c.IndexOf("BrilhoAuto.ps1", StringComparison.OrdinalIgnoreCase) >= 0) {
                        try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); } catch { }
                    }
                }
            }
        } catch { }
        try {
            string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "BrilhoAuto.lnk");
            if (File.Exists(lnk)) File.Delete(lnk);
        } catch { }
    }

    // ---------- janela ----------
    public void Mostra() {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Posiciona();
        Activate();
    }

    void Sair() {
        sair = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (!sair && e.CloseReason == CloseReason.UserClosing) {
            e.Cancel = true;                       // o X so minimiza: o app continua controlando o brilho
            WindowState = FormWindowState.Minimized;
            return;
        }
        SystemEvents.DisplaySettingsChanged -= AoMudarTela;
        tAuto.Stop();
        foreach (Mon m in mons) FechaCamada(m);
        tray.Visible = false; tray.Dispose();
        lock (lk) { foreach (Mon m in mons) foreach (IntPtr h in m.Fis) Nat.DestroyPhysicalMonitor(h); mons.Clear(); }
        base.OnFormClosing(e);
    }

    // ---------- inicio ----------
    static EventWaitHandle sinal;

    [STAThread]
    static void Main(string[] args) {
        bool novo;
        Mutex mtx = new Mutex(true, "BrilhoControladorTolonio", out novo);
        if (!novo) {
            try { EventWaitHandle.OpenExisting("BrilhoControladorMostrar").Set(); } catch { }
            return;
        }
        sinal = new EventWaitHandle(false, EventResetMode.AutoReset, "BrilhoControladorMostrar");
        bool min = args.Length > 0 && args[0].ToLower() == "/min";
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        App f = new App(min);
        Thread t = new Thread(delegate() {
            while (true) {
                sinal.WaitOne();
                try { f.BeginInvoke(new Action(f.Mostra)); } catch { }
            }
        });
        t.IsBackground = true; t.Start();
        Application.Run(f);
        GC.KeepAlive(mtx);
    }
}
