using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class GokturkKlavye
{
    // Mirrors keymap.json "map": character the active layout produces -> code point to type.
    static readonly string[,] MapSrc = {
        {"a","10C00"},{"A","10C00"},
        {"e","10C00"},{"E","10C00"},
        {"ı","10C03"},{"I","10C03"},
        {"i","10C03"},{"İ","10C03"},
        {"o","10C06"},{"O","10C06"},
        {"u","10C06"},{"U","10C06"},
        {"ö","10C07"},{"Ö","10C07"},
        {"ü","10C07"},{"Ü","10C07"},

        {"b","10C09"},{"B","10C0B"},
        {"d","10C11"},{"D","10C13"},
        {"g","10C0D"},{"G","10C0F"},
        {"ğ","10C0D"},{"Ğ","10C0F"},
        {"k","10C34"},{"K","10C1A"},
        {"l","10C1E"},{"L","10C20"},
        {"n","10C23"},{"N","10C24"},
        {"r","10C3A"},{"R","10C3C"},
        {"s","10C3D"},{"S","10C3E"},
        {"t","10C43"},{"T","10C45"},
        {"y","10C16"},{"Y","10C18"},

        {"c","10C32"},{"C","10C31"},
        {"ç","10C32"},{"Ç","10C31"},
        {"m","10C22"},{"M","10C22"},
        {"p","10C2F"},{"P","10C30"},
        {"z","10C14"},{"Z","10C14"},
        {"ş","10C41"},{"Ş","10C3F"},

        {"q","10C38"},{"Q","10C1C"},
        {"x","10C36"},{"X","10C36"},
        {"w","10C2D"},{"W","10C2D"},
        {"v","10C26"},{"V","10C28"},
        {"f","10C21"},{"F","10C21"},
        {"j","10C2A"},{"J","10C2A"},
        {"h","10C47"},{"H","10C48"},

        {":","205A"}
    };

    // Mirrors keymap.json "labels".
    static readonly string[,] LabelSrc = {
        {"10C00","a / e"},
        {"10C03","ı / i"},
        {"10C06","o / u"},
        {"10C07","ö / ü"},
        {"10C09","b (kalın)"},{"10C0B","b (ince)"},
        {"10C11","d (kalın)"},{"10C13","d (ince)"},
        {"10C0D","g / ğ (kalın)"},{"10C0F","g / ğ (ince)"},
        {"10C34","k (kalın, a/ı ile)"},{"10C1A","k (ince, e/i ile)"},
        {"10C1E","l (kalın)"},{"10C20","l (ince)"},
        {"10C23","n (kalın)"},{"10C24","n (ince)"},
        {"10C3A","r (kalın)"},{"10C3C","r (ince)"},
        {"10C3D","s (kalın)"},{"10C3E","s (ince)"},
        {"10C43","t (kalın)"},{"10C45","t (ince)"},
        {"10C16","y (kalın)"},{"10C18","y (ince)"},
        {"10C32","ç"},{"10C31","ıç / iç"},
        {"10C22","m"},
        {"10C2F","p"},{"10C30","op / up"},
        {"10C14","z"},
        {"10C41","ş"},{"10C3F","aş / ş (kalın)"},
        {"10C38","ok / uk / ko / ku"},{"10C1C","ök / ük / kö / kü"},
        {"10C36","ık / kı"},
        {"10C2D","ñ (ng)"},
        {"10C26","nt / nd"},{"10C28","nç"},
        {"10C21","lt / ld"},
        {"10C2A","ny"},
        {"10C47","ot / ut"},{"10C48","baş"},
        {"205A","⁚ kelime ayracı"}
    };

    static readonly Dictionary<char, int> Map = new Dictionary<char, int>();
    static readonly Dictionary<int, string> Labels = new Dictionary<int, string>();

    static bool enabled = true;
    static IntPtr hook = IntPtr.Zero;
    static readonly LowLevelKeyboardProc hookProc = HookCallback; // kept in a static field so the GC never collects it
    static readonly bool[] swallowed = new bool[256];
    static NotifyIcon tray;
    static IntPtr iconHandle = IntPtr.Zero;
    static HotkeyWindow hotkeyWindow;
    static Form tableForm;
    static ToolStripMenuItem toggleItem, startupItem;
    static bool hookTest;
    static readonly List<string> testLog = new List<string>();
    static readonly IntPtr TestMark = (IntPtr)0x474B5431;

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunValue = "GokturkKlavye";

    static GokturkKlavye()
    {
        for (int i = 0; i < MapSrc.GetLength(0); i++)
            Map[MapSrc[i, 0][0]] = Convert.ToInt32(MapSrc[i, 1], 16);
        for (int i = 0; i < LabelSrc.GetLength(0); i++)
            Labels[Convert.ToInt32(LabelSrc[i, 0], 16)] = LabelSrc[i, 1];
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--selftest") return SelfTest();
        if (args.Length > 0 && args[0] == "--hooktest") return HookTest();

        bool createdNew;
        using (Mutex mutex = new Mutex(true, "GokturkKlavye_SingleInstance", out createdNew))
        {
            if (!createdNew) return 0;
            Application.EnableVisualStyles();

            ContextMenuStrip menu = new ContextMenuStrip();
            toggleItem = new ToolStripMenuItem("Aç / Kapat (Ctrl+Shift+G)", null, delegate { Toggle(); });
            startupItem = new ToolStripMenuItem("Windows ile başlat", null, delegate
            {
                SetStartup(!StartupEnabled());
                startupItem.Checked = StartupEnabled();
            });
            menu.Items.Add(toggleItem);
            menu.Items.Add(startupItem);
            menu.Items.Add(new ToolStripMenuItem("Harf tablosu", null, delegate { ShowTable(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Çıkış", null, delegate { Application.ExitThread(); }));
            menu.Opening += delegate
            {
                toggleItem.Checked = enabled;
                startupItem.Checked = StartupEnabled();
            };

            tray = new NotifyIcon();
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Toggle(); };
            UpdateIcon();
            tray.Visible = true;

            hotkeyWindow = new HotkeyWindow();
            if (!RegisterHotKey(hotkeyWindow.Handle, 1, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, (uint)Keys.G))
                tray.ShowBalloonTip(2000, "Göktürk Klavye", "Ctrl+Shift+G kısayolu başka bir uygulamada kullanılıyor.", ToolTipIcon.Warning);

            hook = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero)
                tray.ShowBalloonTip(2000, "Göktürk Klavye", "Klavye kancası kurulamadı.", ToolTipIcon.Error);

            Application.Run();

            UnhookWindowsHookEx(hook);
            UnregisterHotKey(hotkeyWindow.Handle, 1);
            hotkeyWindow.DestroyHandle();
            tray.Visible = false;
            tray.Dispose();
            DestroyIcon(iconHandle);
        }
        return 0;
    }

    static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            int msg = wParam.ToInt32();
            // In --hooktest only the test's own marked keys are handled (modifiers pass so the key state updates); real typing is untouched.
            bool handle = hookTest
                ? k.dwExtraInfo == TestMark && !IsModifier(k.vkCode)
                : (k.flags & LLKHF_INJECTED) == 0;
            if (handle && k.vkCode < 256)
            {
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    string send = enabled && !ModifierHeld() ? Translate(k.vkCode, k.scanCode) : null;
                    if (hookTest)
                    {
                        testLog.Add(send == null ? "pass" : "U+" + char.ConvertToUtf32(send, 0).ToString("X"));
                        return (IntPtr)1;
                    }
                    if (send != null)
                    {
                        swallowed[k.vkCode] = true;
                        SendText(send);
                        return (IntPtr)1;
                    }
                }
                else if (hookTest) return (IntPtr)1;
                else if ((msg == WM_KEYUP || msg == WM_SYSKEYUP) && swallowed[k.vkCode])
                {
                    swallowed[k.vkCode] = false;
                    return (IntPtr)1;
                }
            }
        }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    // Ctrl, Alt or Win held. Turkish Q AltGr arrives as Ctrl+Alt, so it is covered too.
    static bool ModifierHeld()
    {
        return Down(VK_CONTROL) || Down(VK_MENU) || Down(VK_LWIN) || Down(VK_RWIN);
    }

    static bool IsModifier(uint vk)
    {
        return (vk >= 0x10 && vk <= 0x12) || (vk >= 0xA0 && vk <= 0xA5) || vk == VK_LWIN || vk == VK_RWIN;
    }

    static bool Down(int vk)
    {
        return (GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    static string Translate(uint vk, uint scan)
    {
        uint tid = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        IntPtr hkl = GetKeyboardLayout(tid);
        byte[] state = new byte[256];
        if (Down(VK_SHIFT)) state[VK_SHIFT] = 0x80;
        if (Down(VK_LSHIFT)) state[VK_LSHIFT] = 0x80;
        if (Down(VK_RSHIFT)) state[VK_RSHIFT] = 0x80;
        if ((GetKeyState(VK_CAPITAL) & 1) != 0) state[VK_CAPITAL] = 1;
        char c = CharFor(vk, scan, state, hkl);
        return c == '\0' ? null : ToSend(c);
    }

    static char CharFor(uint vk, uint scan, byte[] state, IntPtr hkl)
    {
        char[] buf = new char[8];
        // wFlags 0x4: leave the kernel keyboard state alone so the user's dead keys keep working.
        int n = ToUnicodeEx(vk, scan, state, buf, buf.Length, 0x4, hkl);
        return n == 1 ? buf[0] : '\0';
    }

    // The single "char -> what to send" decision, shared by the hook and the selftest.
    static string ToSend(char c)
    {
        int cp;
        return Map.TryGetValue(c, out cp) ? char.ConvertFromUtf32(cp) : null;
    }

    static void SendText(string s)
    {
        INPUT[] inputs = new INPUT[s.Length * 2];
        for (int i = 0; i < s.Length; i++)
        {
            inputs[2 * i] = UnicodeInput(s[i], KEYEVENTF_UNICODE);
            inputs[2 * i + 1] = UnicodeInput(s[i], KEYEVENTF_UNICODE | KEYEVENTF_KEYUP);
        }
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
    }

    static INPUT UnicodeInput(char unit, uint flags)
    {
        INPUT inp = new INPUT();
        inp.type = INPUT_KEYBOARD;
        inp.u.ki.wScan = unit;
        inp.u.ki.dwFlags = flags;
        return inp;
    }

    static void Toggle()
    {
        enabled = !enabled;
        UpdateIcon();
        tray.ShowBalloonTip(1000, "Göktürk Klavye", enabled ? "Göktürk klavye: AÇIK" : "Göktürk klavye: KAPALI", ToolTipIcon.None);
    }

    static void UpdateIcon()
    {
        IntPtr old = iconHandle;
        using (Bitmap bmp = DrawIcon(enabled))
            iconHandle = bmp.GetHicon();
        tray.Icon = Icon.FromHandle(iconHandle);
        tray.Text = enabled ? "Göktürk klavye: AÇIK" : "Göktürk klavye: KAPALI";
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    static Bitmap DrawIcon(bool on)
    {
        Bitmap bmp = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bmp))
        using (Font font = new Font("Segoe UI Historic", 32, FontStyle.Bold, GraphicsUnit.Pixel))
        using (Brush bg = new SolidBrush(on ? Color.FromArgb(150, 20, 20) : Color.FromArgb(80, 80, 80)))
        using (Brush fg = new SolidBrush(on ? Color.White : Color.FromArgb(170, 170, 170)))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.FillRectangle(bg, 0, 0, 32, 32);
            g.DrawString(char.ConvertFromUtf32(0x10C00), font, fg, new RectangleF(0, 0, 32, 32), sf);
        }
        return bmp;
    }

    static bool StartupEnabled()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue(RunValue) != null;
    }

    static void SetStartup(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (on) k.SetValue(RunValue, "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue(RunValue, false);
        }
    }

    static void ShowTable()
    {
        if (tableForm != null && !tableForm.IsDisposed) { tableForm.Activate(); return; }

        // One row per Old Turkic letter, listing every key that types it, in keymap order.
        List<int> order = new List<int>();
        Dictionary<int, string> keys = new Dictionary<int, string>();
        for (int i = 0; i < MapSrc.GetLength(0); i++)
        {
            int cp = Convert.ToInt32(MapSrc[i, 1], 16);
            if (!keys.ContainsKey(cp)) { order.Add(cp); keys[cp] = MapSrc[i, 0]; }
            else keys[cp] += "  " + MapSrc[i, 0];
        }

        Font keyFont = new Font("Segoe UI", 11f);
        Font letterFont = new Font("Segoe UI Historic", 24f);
        Font headFont = new Font("Segoe UI", 10f, FontStyle.Bold);

        TableLayoutPanel t = new TableLayoutPanel();
        t.ColumnCount = 3;
        t.AutoSize = true;
        t.Padding = new Padding(12);
        t.Controls.Add(Cell("Tuş", headFont), 0, 0);
        t.Controls.Add(Cell("Harf", headFont), 1, 0);
        t.Controls.Add(Cell("Açıklama", headFont), 2, 0);
        int row = 1;
        foreach (int cp in order)
        {
            t.Controls.Add(Cell(keys[cp], keyFont), 0, row);
            t.Controls.Add(Cell(char.ConvertFromUtf32(cp), letterFont), 1, row);
            t.Controls.Add(Cell(Labels[cp] + "  (U+" + cp.ToString("X") + ")", keyFont), 2, row);
            row++;
        }

        Form f = new Form();
        f.Text = "Göktürk harf tablosu";
        f.ShowIcon = false;
        f.StartPosition = FormStartPosition.CenterScreen;
        f.Size = new Size(520, 700);
        f.AutoScroll = true;
        f.Controls.Add(t);
        f.FormClosed += delegate { keyFont.Dispose(); letterFont.Dispose(); headFont.Dispose(); };
        tableForm = f;
        f.Show();
    }

    static Label Cell(string text, Font font)
    {
        Label l = new Label();
        l.Text = text;
        l.Font = font;
        l.AutoSize = true;
        l.Anchor = AnchorStyles.Left;
        l.Margin = new Padding(6, 2, 18, 2);
        return l;
    }

    static int SelfTest()
    {
        StringBuilder o = new StringBuilder();
        bool ok = true;

        // 1. Table: one-char keys, no duplicates, valid code points with labels.
        if (Map.Count != MapSrc.GetLength(0)) { ok = false; o.AppendLine("FAIL duplicate key in table"); }
        for (int i = 0; i < MapSrc.GetLength(0); i++)
            if (MapSrc[i, 0].Length != 1) { ok = false; o.AppendLine("FAIL key not one char: " + MapSrc[i, 0]); }
        foreach (KeyValuePair<char, int> kv in Map)
        {
            string s = char.ConvertFromUtf32(kv.Value);
            bool valid = kv.Value == 0x205A
                ? s.Length == 1
                : kv.Value >= 0x10C00 && kv.Value <= 0x10C48 && s.Length == 2 && char.IsHighSurrogate(s[0]) && char.IsLowSurrogate(s[1]);
            if (!valid) { ok = false; o.AppendLine("FAIL bad value for '" + kv.Key + "': " + kv.Value.ToString("X")); }
            if (!Labels.ContainsKey(kv.Value)) { ok = false; o.AppendLine("FAIL no label for " + kv.Value.ToString("X")); }
        }
        o.AppendLine("table: " + Map.Count + " keys, " + Labels.Count + " labels");

        // 2. Every Turkish letter plus q w x, both cases, goes through ToSend to the table value.
        string letters = "abcçdefgğhıijklmnoöprsştuüvyzqwx" + "ABCÇDEFGĞHIİJKLMNOÖPRSŞTUÜVYZQWX:";
        int sent = 0;
        foreach (char c in letters)
        {
            string s = ToSend(c);
            if (s == null) { ok = false; o.AppendLine("FAIL not mapped: " + c); continue; }
            if (char.ConvertToUtf32(s, 0) != Map[c]) { ok = false; o.AppendLine("FAIL ToSend mismatch: " + c); continue; }
            sent++;
        }
        foreach (char c in "0123456789 .,;-_'\"\t\r")
            if (ToSend(c) != null) { ok = false; o.AppendLine("FAIL should pass through: U+" + ((int)c).ToString("X4")); }
        o.AppendLine("ToSend: " + sent + "/" + letters.Length + " letters ok, digits/punctuation pass through");

        // 3. INPUT struct size must match what SendInput expects on this bitness.
        int size = Marshal.SizeOf(typeof(INPUT));
        int want = IntPtr.Size == 8 ? 40 : 28;
        if (size != want) { ok = false; o.AppendLine("FAIL sizeof(INPUT)=" + size + " want " + want); }
        o.AppendLine("sizeof(INPUT)=" + size + " (" + (IntPtr.Size * 8) + "-bit)");

        // 4. Every loaded layout (read only, nothing is loaded) yields a char for VK_A..VK_Z with and without Shift.
        int n = GetKeyboardLayoutList(0, null);
        IntPtr[] layouts = new IntPtr[n];
        GetKeyboardLayoutList(n, layouts);
        if (n == 0) { ok = false; o.AppendLine("FAIL no keyboard layouts"); }
        foreach (IntPtr hkl in layouts)
        {
            o.AppendLine("layout " + hkl.ToInt64().ToString("X8") + ":");
            for (int shift = 0; shift < 2; shift++)
            {
                byte[] state = new byte[256];
                if (shift == 1) { state[VK_SHIFT] = 0x80; state[VK_LSHIFT] = 0x80; }
                StringBuilder line = new StringBuilder();
                for (uint vk = 0x41; vk <= 0x5A; vk++)
                {
                    char c = CharFor(vk, MapVirtualKeyEx(vk, 0, hkl), state, hkl);
                    if (c == '\0' || char.IsControl(c)) { ok = false; line.Append('?'); }
                    else line.Append(c);
                }
                o.AppendLine("  " + (shift == 1 ? "shift " : "plain ") + line);
            }
            // Info only: which table keys this layout can reach at all (plain/Shift on any key).
            HashSet<char> reach = new HashSet<char>();
            for (uint vk = 1; vk < 255; vk++)
                for (int shift = 0; shift < 2; shift++)
                {
                    byte[] state = new byte[256];
                    if (shift == 1) { state[VK_SHIFT] = 0x80; state[VK_LSHIFT] = 0x80; }
                    char c = CharFor(vk, MapVirtualKeyEx(vk, 0, hkl), state, hkl);
                    if (c != '\0') reach.Add(c);
                }
            StringBuilder missing = new StringBuilder();
            foreach (char c in Map.Keys) if (!reach.Contains(c)) missing.Append(c);
            o.AppendLine("  table keys reachable: " + (Map.Count - missing.Length) + "/" + Map.Count + (missing.Length > 0 ? ", not on this layout: " + missing : ""));
        }

        // 5. Font present and the tray icon actually draws a glyph.
        using (Font f = new Font("Segoe UI Historic", 12))
        {
            if (f.Name != "Segoe UI Historic") { ok = false; o.AppendLine("FAIL font Segoe UI Historic missing (got " + f.Name + ")"); }
            else o.AppendLine("font: Segoe UI Historic present");
        }
        for (int on = 1; on >= 0; on--)
        {
            using (Bitmap bmp = DrawIcon(on == 1))
            {
                Color bg = bmp.GetPixel(0, 0);
                int ink = 0;
                for (int y = 0; y < bmp.Height; y++)
                    for (int x = 0; x < bmp.Width; x++)
                        if (bmp.GetPixel(x, y).ToArgb() != bg.ToArgb()) ink++;
                IntPtr h = bmp.GetHicon();
                bool hOk = h != IntPtr.Zero && DestroyIcon(h);
                if (ink < 20 || !hOk) { ok = false; o.AppendLine("FAIL icon " + (on == 1 ? "on" : "off") + " ink=" + ink + " hicon=" + hOk); }
                else o.AppendLine("icon " + (on == 1 ? "on" : "off") + ": " + ink + " glyph pixels");
            }
        }

        o.AppendLine(ok ? "PASS" : "FAIL");
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.txt"), o.ToString(), new UTF8Encoding(true));
        if (AttachConsole(ATTACH_PARENT_PROCESS)) Console.Write(o.ToString());
        return ok ? 0 : 1;
    }

    // Installs the real hook, injects marked keys and checks what the hook decides. Nothing is typed anywhere.
    static int HookTest()
    {
        hookTest = true;
        hook = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hooktest.txt"), "FAIL hook not installed"); return 1; }

        bool done = false;
        Thread t = new Thread(delegate()
        {
            Thread.Sleep(300);
            Tap(0x42);                                         // b
            Key(VK_SHIFT, false); Tap(0x42); Key(VK_SHIFT, true);   // B
            Key(VK_SHIFT, false); Tap(0xBA); Key(VK_SHIFT, true);   // : on US (Shift+;)
            Key(VK_CONTROL, false); Tap(0x42); Key(VK_CONTROL, true); // Ctrl+B must pass
            Tap(0x31);                                         // 1 must pass
            Thread.Sleep(500);
            done = true;
        });
        t.Start();
        while (!done) { Application.DoEvents(); Thread.Sleep(5); }
        UnhookWindowsHookEx(hook);

        string[] want = { "U+10C09", "U+10C0B", "U+205A", "pass", "pass" };
        string got = string.Join(" ", testLog.ToArray());
        bool ok = got == string.Join(" ", want);
        string report = "want " + string.Join(" ", want) + "\r\ngot  " + got + "\r\n" + (ok ? "PASS" : "FAIL") + "\r\n";
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hooktest.txt"), report);
        return ok ? 0 : 1;
    }

    static void Tap(ushort vk) { Key(vk, false); Key(vk, true); }

    static void Key(int vk, bool up)
    {
        INPUT inp = new INPUT();
        inp.type = INPUT_KEYBOARD;
        inp.u.ki.wVk = (ushort)vk;
        inp.u.ki.dwFlags = up ? KEYEVENTF_KEYUP : 0;
        inp.u.ki.dwExtraInfo = TestMark;
        SendInput(1, new INPUT[] { inp }, Marshal.SizeOf(typeof(INPUT)));
    }

    class HotkeyWindow : NativeWindow
    {
        public HotkeyWindow() { CreateHandle(new CreateParams()); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY) Toggle();
            base.WndProc(ref m);
        }
    }

    const int WH_KEYBOARD_LL = 13;
    const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_HOTKEY = 0x312;
    const uint LLKHF_INJECTED = 0x10;
    const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_CAPITAL = 0x14;
    const int VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;
    const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;
    const uint MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    const int ATTACH_PARENT_PROCESS = -1;

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

#pragma warning disable 0649
    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
#pragma warning restore 0649

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    // Union sized by MOUSEINPUT, the largest member, so INPUT is 40 bytes on x64.
    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string lpModuleName);
    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr lpdwProcessId);
    [DllImport("user32.dll")]
    static extern IntPtr GetKeyboardLayout(uint idThread);
    [DllImport("user32.dll")]
    static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[] lpList);
    [DllImport("user32.dll")]
    static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")]
    static extern short GetKeyState(int nVirtKey);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int ToUnicodeEx(uint wVirtKey, uint wScanCode, byte[] lpKeyState, [Out] char[] pwszBuff, int cchBuff, uint wFlags, IntPtr dwhkl);
    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("kernel32.dll")]
    static extern bool AttachConsole(int dwProcessId);
}
