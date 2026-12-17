// Harmless visual prank: overlay window only. No files, registry or system settings are touched.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

static class Native {
    public delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct PT { public int X, Y; }
    [DllImport("user32.dll")] public static extern IntPtr SetWindowsHookEx(int id, Hook fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(PT p);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] public static extern int GetClassName(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
}

class App : ApplicationContext {
    Native.Hook mouseFn, keyFn;
    IntPtr mouseHook, keyHook;
    NotifyIcon tray;
    MenuItem sound;
    Show show;
    System.Windows.Forms.Timer delay = new System.Windows.Forms.Timer();
    Point clickAt;
    volatile bool armed;
    DateTime armedUntil;
    volatile object hover;   // Hover sample of the "Refresh" menu item
    class Hover { public System.Windows.Rect R; public IntPtr Window; }
    static volatile bool logging;
    static string lastLog;

    static void Log(string msg) {
        if (!logging || msg == lastLog) return;
        lastLog = msg;
        try { File.AppendAllText(Path.Combine(Application.StartupPath, "refresh-log.txt"), DateTime.Now.ToString("HH:mm:ss.fff ") + msg + "\r\n"); } catch { }
    }

    static IntPtr RootAt(Native.PT p) { return Native.GetAncestor(Native.WindowFromPoint(p), 2); }

    static string ClassOf(IntPtr h) {
        StringBuilder s = new StringBuilder(128);
        Native.GetClassName(h, s, 128);
        return s.ToString();
    }

    static bool IsDesktop(string c) { return c == "Progman" || c == "WorkerW"; }

    static bool IsRefresh(AutomationElement e) {
        return e != null && e.Current.Name.Replace("&", "").StartsWith("Refresh", StringComparison.OrdinalIgnoreCase);
    }

    public App() {
        mouseFn = OnMouse; keyFn = OnKey;
        IntPtr mod = Native.GetModuleHandle(null);
        mouseHook = Native.SetWindowsHookEx(14, mouseFn, mod, 0);
        keyHook = Native.SetWindowsHookEx(13, keyFn, mod, 0);
        sound = new MenuItem("Sound"); sound.Checked = true;
        sound.Click += delegate { sound.Checked = !sound.Checked; };
        tray = new NotifyIcon();
        tray.Icon = SystemIcons.Warning;
        tray.Text = "Horror Prank (armed)";
        tray.ContextMenu = new ContextMenu(new MenuItem[] {
            new MenuItem("Test now", delegate { Trigger(Cursor.Position); }),
            sound,
            new MenuItem("Debug log", delegate(object o, EventArgs a) { MenuItem m = (MenuItem)o; m.Checked = !m.Checked; logging = m.Checked; }),
            new MenuItem("Exit", delegate { Quit(); }) });
        tray.Visible = true;
        delay.Interval = 1000;
        delay.Tick += delegate { delay.Stop(); Start(); };
        Thread t = new Thread(Watch); t.IsBackground = true; t.SetApartmentState(ApartmentState.MTA); t.Start();
    }

    // Finds the on-screen rectangle of "Refresh" in the menu under the mouse (modern or classic).
    void Watch() {
        while (true) {
            Thread.Sleep(armed ? 50 : 200);
            if (!armed) continue;
            if (DateTime.UtcNow > armedUntil) { armed = false; continue; }
            try {
                Native.PT p = new Native.PT();
                p.X = Cursor.Position.X; p.Y = Cursor.Position.Y;
                IntPtr root = RootAt(p);
                string cls = ClassOf(root);
                if (IsDesktop(cls)) continue;
                AutomationElement e = null;
                try { e = AutomationElement.FromPoint(new System.Windows.Point(p.X, p.Y)); } catch (Exception x) { Log("FromPoint failed: " + x.Message); }
                if (!IsRefresh(e))     // XAML menus often return only the host: search inside the menu window
                    e = AutomationElement.FromHandle(root).FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.NameProperty, "Refresh", PropertyConditionFlags.IgnoreCase));
                if (e == null) { Log("no Refresh item in window " + cls); continue; }
                Hover h = new Hover(); h.R = e.Current.BoundingRectangle; h.Window = root; hover = h;
                Log("Refresh found in " + cls + " at " + h.R);
            } catch (Exception x) { Log("search failed: " + x.Message); }
        }
    }

    IntPtr OnMouse(int code, IntPtr w, IntPtr l) {
        if (code >= 0 && show == null) {
            int msg = w.ToInt32();
            Native.PT p = (Native.PT)Marshal.PtrToStructure(l, typeof(Native.PT));
            if (msg == 0x205 && IsDesktop(ClassOf(RootAt(p)))) { hover = null; armedUntil = DateTime.UtcNow.AddSeconds(30); armed = true; Log("desktop right-click"); }
            else if (msg == 0x201 && armed) {
                Hover h = (Hover)hover;
                bool hit = h != null && h.Window == RootAt(p) && h.R.Contains(p.X, p.Y);
                Log("click " + p.X + "," + p.Y + " refresh=" + hit);
                if (hit) Trigger(new Point(p.X, p.Y));
            }
        }
        return Native.CallNextHookEx(mouseHook, code, w, l);
    }

    IntPtr OnKey(int code, IntPtr w, IntPtr l) {
        if (code >= 0 && Marshal.ReadInt32(l) == 27 && (show != null || delay.Enabled)) {
            delay.Stop();
            if (show != null) show.Close();
            return (IntPtr)1;
        }
        return Native.CallNextHookEx(keyHook, code, w, l);
    }

    void Trigger(Point p) {
        if (show != null || delay.Enabled) return;
        armed = false; clickAt = p; delay.Start();
    }

    void Start() {
        show = new Show(Screen.FromPoint(clickAt).Bounds, sound.Checked);
        show.FormClosed += delegate { show = null; };
        show.Show();
        Native.SetForegroundWindow(show.Handle);
    }

    void Quit() {
        Native.UnhookWindowsHookEx(mouseHook); Native.UnhookWindowsHookEx(keyHook);
        if (show != null) show.Close();
        tray.Visible = false;
        ExitThread();
    }

    [STAThread]
    static void Main() {
        bool first;
        using (new Mutex(true, "HorrorPrankSingle", out first)) {
            if (!first) return;
            try { Native.SetProcessDpiAwarenessContext((IntPtr)(-4)); } catch { Native.SetProcessDPIAware(); }
            Application.Run(new App());
        }
    }
}

// Timeline in seconds after the 1 s delay
class Show : Form {
    const double Rise = 0.8, Walk = 1.8, Red = 4.6, Face = 5.6, Blue = 7.2, End = 12.0;
    int W = 960, H;
    Bitmap shot, small, scene, output;
    int[] src, dst;
    System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    Stopwatch clock = Stopwatch.StartNew();
    Random rnd = new Random();
    SoundPlayer player;
    double t;
    bool cursorHidden;

    public Show(Rectangle b, bool sound) {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = b; TopMost = true; ShowInTaskbar = false; DoubleBuffered = true;
        shot = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(b.Location, Point.Empty, b.Size);
        H = W * b.Height / b.Width;
        small = new Bitmap(shot, W, H);
        scene = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        output = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        src = new int[W * H]; dst = new int[W * H];
        if (sound) { player = new SoundPlayer(Audio()); player.Play(); }
        timer.Interval = 30;
        timer.Tick += delegate {
            t = clock.Elapsed.TotalSeconds;
            if (t >= End) { Close(); return; }
            if (t >= Blue && !cursorHidden) { Cursor.Hide(); cursorHidden = true; }
            if (t >= 0.25 && t < Blue) Render();
            Invalidate();
        };
        timer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e) {
        timer.Dispose();
        if (player != null) player.Stop();
        if (cursorHidden) Cursor.Show();
        shot.Dispose(); small.Dispose(); scene.Dispose(); output.Dispose();
        base.OnFormClosed(e);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        if (t >= Blue) { BlueScreen(g); return; }
        if (t < 0.25) { g.DrawImageUnscaled(shot, 0, 0); return; }
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(output, ClientRectangle);
    }

    static double Clamp(double v) { return Math.Max(0, Math.Min(1, v)); }

    void Render() {
        double power = t < Red ? Clamp((t - 0.25) / 4) * 0.45 : 1;
        using (Graphics g = Graphics.FromImage(scene)) {
            g.DrawImage(small, 0, 0, W, H);
            using (SolidBrush dim = new SolidBrush(Color.FromArgb((int)(150 * Clamp((t - 0.5) / 4)), 8, 0, 8)))
                g.FillRectangle(dim, 0, 0, W, H);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (t >= Rise && t < Face) Monster(g);
            if (t >= Face) {
                double k = Clamp((t - Face) / 0.5);
                DrawHead(g, W / 2f, H * 0.5f, (float)(H * (0.3 + 0.35 * k + 0.02 * Math.Sin(t * 40))), 0.6 + 0.4 * k);
            }
        }
        Glitch(power);
    }

    // ---------- 3D creature ----------
    class Part { public double Z; public PointF A, B; public float Ra, Rb; public Color C; }
    List<Part> parts = new List<Part>();
    double dist, grow;

    PointF Project(double x, double y, double z, out double depth) {
        const double yaw = 0.45;
        double rx = x * Math.Cos(yaw) + z * Math.Sin(yaw);
        depth = dist - x * Math.Sin(yaw) + z * Math.Cos(yaw);
        depth = Math.Max(1.5, depth);
        double f = H * 1.1;
        return new PointF((float)(W / 2 + rx * f / depth), (float)(H * 0.52 + (3.2 - y * grow) * f / depth));
    }

    void Bone(double[] a, double[] b, double ra, double rb, Color c) {
        double za, zb;
        Part p = new Part();
        p.A = Project(a[0], a[1], a[2], out za);
        p.B = Project(b[0], b[1], b[2], out zb);
        p.Ra = (float)(ra * H * 1.1 / za); p.Rb = (float)(rb * H * 1.1 / zb);
        p.Z = (za + zb) / 2; p.C = c;
        parts.Add(p);
    }

    static double[] V(double x, double y, double z) { return new double[] { x, y, z }; }

    void Monster(Graphics g) {
        grow = Clamp((t - Rise) / (Walk - Rise));
        dist = t < Red ? 40 - 29 * Clamp((t - Walk) / (Red - Walk)) : 11 - 4 * Clamp((t - Red) / (Face - Red));
        double ph = t * 6, bob = Math.Sin(ph * 2) * 0.15;
        Color flesh = Color.FromArgb(58, 8, 14), blood = Color.FromArgb(105, 14, 20), cold = Color.FromArgb(32, 40, 90);
        parts.Clear();
        double[] pelvis = V(0, 4.2 + bob, 2), chest = V(0, 5.6 + bob, -0.3), head = V(Math.Sin(t * 9) * 0.2, 5.2 + bob, -2.4);
        Bone(pelvis, chest, 0.5, 1.1, flesh);
        Bone(chest, head, 0.7, 0.5, flesh);
        for (int i = 0; i < 5; i++) {          // ribs and spine spikes
            double k = i / 4.0, z = 1.6 - 2.1 * k, y = 4.35 + 1.25 * k + bob;
            Bone(V(0, y + 0.4, z), V(0, y + 1.5 + 0.5 * Math.Sin(i * 2.3), z + 0.5), 0.2, 0.02, flesh);
            for (int s = -1; s <= 1; s += 2) {
                double[] side = V(s * (0.8 + 0.5 * k), y - 0.3, z);
                Bone(V(0, y + 0.3, z), side, 0.16, 0.13, blood);
                Bone(side, V(s * 0.25, y - 1.2 - 0.3 * k, z - 0.2), 0.13, 0.06, blood);
            }
        }
        for (int s = -1; s <= 1; s += 2) {
            double a = ph + (s > 0 ? 0 : Math.PI);
            Color c = s > 0 ? blood : cold;
            double[] knee = V(s * 1.7, 2.7, 0.6), ankle = V(s * 1.3, 1 + Math.Max(0, Math.Sin(a)) * 0.5, 2.4);
            double[] foot = V(s * 1.5, Math.Max(0, Math.Sin(a)) * 0.8, 1.6 + Math.Cos(a));
            Bone(pelvis, knee, 0.5, 0.25, flesh); Bone(knee, ankle, 0.25, 0.18, c); Bone(ankle, foot, 0.2, 0.12, c);
            double lift = Math.Max(0, -Math.Sin(a));
            double[] elbow = V(s * 2.8, 3.4 + lift, 0), hand = V(s * 2.3, 0.2 + lift * 1.2, -1.6 - Math.Cos(a));
            Bone(chest, elbow, 0.55, 0.25, flesh); Bone(elbow, hand, 0.3, 0.2, c);
            for (int f = -1; f <= 1; f++) Bone(hand, V(hand[0] + f * 0.6, hand[1] - 0.4, hand[2] - 0.8), 0.14, 0.02, c);
            Bone(foot, V(foot[0] + s * 0.3, foot[1] - 0.1, foot[2] - 0.8), 0.14, 0.03, c);
        }
        parts.Sort(delegate(Part x, Part y) { return y.Z.CompareTo(x.Z); });
        foreach (Part p in parts) Capsule(g, p);
        double depth; PointF h = Project(head[0], head[1], head[2], out depth);
        DrawHead(g, h.X, h.Y, (float)(1.35 * H * 1.1 / depth), 0.45 + 0.25 * Math.Sin(t * 5));
    }

    static void Capsule(Graphics g, Part p) {
        double a = Math.Atan2(p.B.Y - p.A.Y, p.B.X - p.A.X) + Math.PI / 2;
        float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
        using (SolidBrush b = new SolidBrush(p.C)) {
            g.FillPolygon(b, new PointF[] {
                new PointF(p.A.X + c * p.Ra, p.A.Y + s * p.Ra), new PointF(p.B.X + c * p.Rb, p.B.Y + s * p.Rb),
                new PointF(p.B.X - c * p.Rb, p.B.Y - s * p.Rb), new PointF(p.A.X - c * p.Ra, p.A.Y - s * p.Ra) });
            g.FillEllipse(b, p.A.X - p.Ra, p.A.Y - p.Ra, p.Ra * 2, p.Ra * 2);
            g.FillEllipse(b, p.B.X - p.Rb, p.B.Y - p.Rb, p.Rb * 2, p.Rb * 2);
        }
        using (Pen light = new Pen(Color.FromArgb(70, 230, 80, 70), Math.Max(1, p.Rb * 0.35f)))
            g.DrawLine(light, p.A.X - p.Ra * 0.35f, p.A.Y - p.Ra * 0.35f, p.B.X - p.Rb * 0.35f, p.B.Y - p.Rb * 0.35f);
    }

    static void DrawHead(Graphics g, float x, float y, float r, double open) {
        using (SolidBrush skin = new SolidBrush(Color.FromArgb(52, 6, 12)))
        using (SolidBrush lump = new SolidBrush(Color.FromArgb(92, 12, 18))) {
            g.FillEllipse(skin, x - r, y - r, r * 2, r * 1.9f);
            Random fixedRnd = new Random(7);
            for (int i = 0; i < 45; i++) {
                double a = fixedRnd.NextDouble() * 6.283, d = 0.55 + fixedRnd.NextDouble() * 0.45;
                float s = r * (0.06f + (float)fixedRnd.NextDouble() * 0.2f);
                g.FillEllipse(i % 2 == 0 ? skin : lump, x + (float)(Math.Cos(a) * d * r) - s / 2, y + (float)(Math.Sin(a) * d * r) - s / 2, s, s);
            }
        }
        float mw = r * 0.68f, mh = r * (float)(0.3 + 0.55 * open), my = y + r * 0.22f;
        using (SolidBrush lips = new SolidBrush(Color.FromArgb(125, 16, 22))) g.FillEllipse(lips, x - mw * 1.12f, my - mh * 0.68f, mw * 2.24f, mh * 1.36f);
        g.FillEllipse(Brushes.Black, x - mw, my - mh * 0.55f, mw * 2, mh * 1.1f);
        using (SolidBrush tooth = new SolidBrush(Color.FromArgb(205, 195, 170)))
            for (int i = 0; i < 13; i++) {
                float u = (i - 6) / 6.5f, tx = x + u * mw, edge = mh * 0.54f * (float)Math.Sqrt(1 - u * u);
                float len = mh * (0.2f + 0.14f * ((i * 5) % 3) / 2f), half = mw * 0.065f;
                g.FillPolygon(tooth, new PointF[] { new PointF(tx - half, my - edge), new PointF(tx + half, my - edge), new PointF(tx, my - edge + len) });
                g.FillPolygon(tooth, new PointF[] { new PointF(tx - half, my + edge), new PointF(tx + half, my + edge), new PointF(tx, my + edge - len) });
            }
        for (int s = -1; s <= 1; s += 2) {
            float ex = x + s * r * 0.36f, ey = y - r * 0.5f, er = r * 0.09f;
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(80, 255, 20, 20))) g.FillEllipse(glow, ex - er * 2, ey - er * 2, er * 4, er * 4);
            g.FillEllipse(Brushes.OrangeRed, ex - er, ey - er * 0.7f, er * 2, er * 1.4f);
        }
    }

    // ---------- shake, slices, RGB split, red bars, flicker ----------
    void Glitch(double p) {
        Rectangle all = new Rectangle(0, 0, W, H);
        BitmapData d = scene.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(d.Scan0, src, 0, src.Length);
        scene.UnlockBits(d);
        int shake = (int)(p * p * 26), sx = rnd.Next(-shake, shake + 1), sy = rnd.Next(-shake, shake + 1);
        int split = (int)(p * 12) + (p > 0.1 ? rnd.Next(3) : 0);
        int flicker = rnd.NextDouble() < p * 0.15 ? 140 : 256;
        bool bars = t >= Red && t < Face + 0.6;
        int left = 0, shift = 0; bool bar = false;
        for (int y = 0; y < H; y++) {
            if (left-- <= 0) {
                left = rnd.Next(3, 24);
                shift = rnd.NextDouble() < p * 0.5 ? (int)((rnd.NextDouble() - 0.5) * p * 130) : 0;
                bar = bars && rnd.NextDouble() < 0.3;
            }
            int row = Math.Max(0, Math.Min(H - 1, y + sy)) * W;
            for (int x = 0; x < W; x++) {
                int u = x + shift + sx;
                int c = src[row + Math.Max(0, Math.Min(W - 1, u))];
                int r = (src[row + Math.Max(0, Math.Min(W - 1, u + split))] >> 16) & 255;
                int gr = (c >> 8) & 255;
                int b = src[row + Math.Max(0, Math.Min(W - 1, u - split))] & 255;
                if (bar) { r = (r + 190) >> 1; gr >>= 2; b >>= 2; }
                if ((y & 3) == 0 && p > 0.15) { r = r * 3 >> 2; gr = gr * 3 >> 2; b = b * 3 >> 2; }
                dst[y * W + x] = unchecked((int)0xFF000000) | (r * flicker >> 8) << 16 | (gr * flicker >> 8) << 8 | (b * flicker >> 8);
            }
        }
        d = output.LockBits(all, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(dst, 0, d.Scan0, dst.Length);
        output.UnlockBits(d);
    }

    void BlueScreen(Graphics g) {
        g.Clear(Color.FromArgb(0, 0, 170));
        string text = "A problem has been detected and Windows has been shut down to prevent damage\nto your computer.\n\n" +
            "DESKTOP_ENTITY_BREACH\n\nIf this is the first time you've seen this stop error screen, restart your\ncomputer. If this screen appears again, follow these steps:\n\n" +
            "Check to make sure nothing is standing behind you. If it is, do not make\nany sudden movements.\n\nTechnical information:\n\n" +
            "*** STOP: 0x000000F6 (0x00000008, 0x00000006, 0x00000000, 0x89A1C000)\n\n*** wallpaper.sys - Address F74E5E0BF base F7485000\n\n" +
            "Beginning dump of physical memory...\nPhysical memory dump complete.\n\nDO NOT REFRESH AGAIN.";
        using (Font f = new Font("Lucida Console", Math.Max(10, ClientSize.Height / 55f), GraphicsUnit.Pixel))
            g.DrawString(text, f, Brushes.White, ClientSize.Width * 0.04f, ClientSize.Height * 0.06f);
        if (t > End - 1.5)
            using (Font f = new Font("Segoe UI", ClientSize.Height / 30f, GraphicsUnit.Pixel))
                g.DrawString("Relax, it was only a prank :)", f, Brushes.Yellow, ClientSize.Width * 0.04f, ClientSize.Height * 0.9f);
    }

    // ---------- synthesized sound, no asset files ----------
    static MemoryStream Audio() {
        const int rate = 22050;
        int n = (int)(rate * (Blue + 0.5));
        MemoryStream m = new MemoryStream();
        BinaryWriter w = new BinaryWriter(m);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2);
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
        Random r = new Random(1);
        for (int i = 0; i < n; i++) {
            double s = (double)i / rate, noise = r.NextDouble() * 2 - 1;
            double v = Clamp(s / Red) * 0.3 * (Math.Sin(s * 6.283 * 46) + Math.Sin(s * 6.283 * 49));
            if (s > Walk && s < Red) v += Math.Exp(-((s - Walk) % 0.52) * 18) * Math.Sin(s * 6.283 * 60) * 0.6;
            if (s >= Red && s < Face) v += noise * (Math.Sin(s * 90) > 0 ? 0.45 : 0.1);
            if (s >= Face && s < Blue) v = 0.35 * noise + 0.3 * Math.Sign(Math.Sin(s * 6.283 * (700 + 250 * Math.Sin(s * 35)))) + 0.2 * Math.Sin(s * 6.283 * 90);
            if (s >= Blue) v = 0.25 * Math.Sign(Math.Sin(s * 6.283 * 440));
            w.Write((short)(Math.Max(-1, Math.Min(1, v)) * 24000));
        }
        m.Position = 0;
        return m;
    }
}
