using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;

namespace ClawdIsland
{
    // All native rectangles are physical pixels. Only the window's requested
    // size, the visible edge inset and the shadow padding are specified in DIP.
    internal sealed class Desktop : IDisposable
    {
        const double Shadow = 10, Inset = 7, CompactHeight = 38;
        const int ExStyle = -20, ToolWindow = 0x80, AppWindow = 0x40000, NoActivate = 0x08000000;
        const int WmActivate = 6, WmMouseActivate = 0x21, WmDisplayChange = 0x7e,
                  WmSettingChange = 0x1a, WmDpiChanged = 0x2e0;
        const uint SwpNoActivate = 0x10, SwpNoOwnerZOrder = 0x200;
        readonly Window window;
        readonly HwndSource source;
        readonly IntPtr handle;
        readonly string positionFile;
        readonly DispatcherTimer refresh;
        IntPtr previousFocus;
        Anchor anchor, visible;
        Rect area = new Rect(0, 0, 1024, 768);
        double scale = 1, width, height;
        bool expanded, dragging, disposed;

        public event Action DisplayChanged;
        public double MaximumWidth { get { return area.Width / scale; } }
        public double MaximumHeight { get { return area.Height / scale; } }

        public Desktop(Window window)
            : this(window, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                       ".config", "clawd-studio", "island-position.txt")) { }

        public Desktop(Window window, string positionFile)
        {
            this.window = window;
            this.positionFile = positionFile;
            handle = new WindowInteropHelper(window).Handle;
            source = HwndSource.FromHwnd(handle);
            window.Topmost = true;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            anchor = Anchor.Load(positionFile);
            // Coalesce the series of display, work-area and DPI changes emitted
            // during docking. Let WPF consume WM_DPICHANGED before positioning.
            refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            refresh.Tick += delegate { refresh.Stop(); Refresh(); };
            source.AddHook(Message);
            ActivateStyle(false);
            SelectScreen();
        }

        void ActivateStyle(bool active)
        {
            int style = (GetWindowLong(handle, ExStyle) | ToolWindow) & ~AppWindow;
            SetWindowLong(handle, ExStyle, active ? style & ~NoActivate : style | NoActivate);
        }

        IntPtr Message(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == WmMouseActivate && !expanded)
            {
                handled = true;
                return new IntPtr(3); // MA_NOACTIVATE still delivers the click.
            }
            if (msg == WmActivate && (w.ToInt64() & 0xffff) != 0 && l != handle)
                previousFocus = l;
            if (msg == WmDisplayChange || msg == WmSettingChange || msg == WmDpiChanged)
            {
                refresh.Stop();
                refresh.Start();
            }
            return IntPtr.Zero;
        }

        public void Resize(double width, double height, bool expanded)
        {
            if (disposed) return;
            bool folding = this.expanded && !expanded;
            if (this.expanded != expanded) ActivateStyle(expanded);
            this.expanded = expanded;
            this.width = width;
            this.height = height;
            Position();
            if (folding && GetForegroundWindow() == handle && previousFocus != IntPtr.Zero
                        && IsWindowVisible(previousFocus) && !IsIconic(previousFocus))
                SetForegroundWindow(previousFocus);
            if (folding) previousFocus = IntPtr.Zero;
        }

        public void Drag()
        {
            if (disposed || dragging || Mouse.LeftButton != MouseButtonState.Pressed) return;
            dragging = true;
            try { window.DragMove(); }
            finally { dragging = false; }
            NativeRect bounds;
            if (disposed || IsIconic(handle) || !GetWindowRect(handle, out bounds)) return;
            Screen screen = Screen.FromHandle(handle);
            var frame = new Rect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            anchor = Anchor.Drop(frame, WorkArea(screen), ScaleFor(screen), Identity(screen));
            if (screen.Primary && anchor.X == 0.5 && anchor.Y == 0) anchor = Anchor.Default;
            anchor.Save(positionFile);
            Refresh();
        }

        public void Reset()
        {
            if (disposed) return;
            anchor = Anchor.Default;
            anchor.Save(positionFile);
            Refresh();
        }

        void Refresh()
        {
            if (disposed || dragging) return;
            SelectScreen();
            Position();
            var changed = DisplayChanged;
            if (changed != null) changed();
        }

        void SelectScreen()
        {
            // Keep the saved monitor and position intact while unplugged.
            Screen screen = Screen.PrimaryScreen;
            if (screen == null) return; // display topology is still changing
            visible = Anchor.Default;
            if (!String.IsNullOrEmpty(anchor.Id))
                foreach (var candidate in Screen.AllScreens)
                    if (Identity(candidate) == anchor.Id)
                    {
                        screen = candidate;
                        visible = anchor;
                        break;
                    }
            Rect work = WorkArea(screen);
            double dpi = ScaleFor(screen);
            if (work.Width > 2 * Inset * dpi && work.Height > 2 * Inset * dpi)
            {
                area = work;
                scale = dpi;
            }
        }

        static Rect WorkArea(Screen screen)
        {
            var b = screen.WorkingArea;
            return new Rect(b.Left, b.Top, b.Width, b.Height);
        }

        void Position()
        {
            if (dragging || width <= 0 || height <= 0 || IsIconic(handle)) return;
            Rect px = visible.Frame(area, scale, width, height);
            window.Width = Math.Min(width, MaximumWidth);
            window.Height = Math.Min(height, MaximumHeight);
            NativeRect current;
            if (GetWindowRect(handle, out current) && current.Left == px.Left && current.Top == px.Top
                && current.Right == px.Right && current.Bottom == px.Bottom) return;
            SetWindowPos(handle, new IntPtr(-1), (int)px.X, (int)px.Y, (int)px.Width, (int)px.Height,
                         SwpNoActivate | SwpNoOwnerZOrder);
        }

        internal struct Anchor
        {
            public string Id;
            public double X, Y;
            public static Anchor Default { get { return new Anchor { X = 0.5 }; } }

            // Record the visible top edge and horizontal center, not a corner
            // of the expanded view. Folding should not shift a centered island.
            public static Anchor Drop(Rect frame, Rect work, double dpi, string id)
            {
                work.Inflate(-Inset * dpi, -Inset * dpi);
                frame.Inflate(-Shadow * dpi, -Shadow * dpi);
                double center = frame.X + frame.Width / 2;
                double x = (center - work.Left) / work.Width;
                double y = (frame.Top - work.Top) / Math.Max(1, work.Height - CompactHeight * dpi);
                if (Math.Abs(center - work.Left - work.Width / 2) <= 8 * dpi) x = 0.5;
                else if (frame.Left < work.Left + 20 * dpi) x = 0;
                else if (frame.Right > work.Right - 20 * dpi) x = 1;
                if (frame.Top < work.Top + 12 * dpi) y = 0;
                else if (frame.Bottom > work.Bottom - 20 * dpi) y = 1;
                return new Anchor { Id = id, X = Math.Max(0, Math.Min(x, 1)), Y = Math.Max(0, Math.Min(y, 1)) };
            }

            public Rect Frame(Rect work, double dpi, double width, double height)
            {
                double w = Math.Min(work.Width, Math.Round(width * dpi));
                double h = Math.Min(work.Height, Math.Round(height * dpi));
                work.Inflate(-Inset * dpi, -Inset * dpi);
                double x = work.Left + work.Width * X - w / 2;
                double y = work.Top + (work.Height - CompactHeight * dpi) * Y - Shadow * dpi;
                work.Inflate(Shadow * dpi, Shadow * dpi);
                return new Rect(Math.Round(Math.Max(work.Left, Math.Min(x, work.Right - w))),
                                Math.Round(Math.Max(work.Top, Math.Min(y, work.Bottom - h))), w, h);
            }

            public static Anchor Load(string path)
            {
                if (String.IsNullOrEmpty(path) || !File.Exists(path)) return Default;
                try
                {
                    var lines = File.ReadAllLines(path);
                    double x, y;
                    var inv = CultureInfo.InvariantCulture;
                    if (lines.Length == 3 && Double.TryParse(lines[1], NumberStyles.Float, inv, out x)
                        && Double.TryParse(lines[2], NumberStyles.Float, inv, out y)
                        && x >= 0 && x <= 1 && y >= 0 && y <= 1)
                        return new Anchor { Id = lines[0], X = x, Y = y };
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return Default;
            }

            public void Save(string path)
            {
                if (String.IsNullOrEmpty(path)) return;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    var inv = CultureInfo.InvariantCulture;
                    File.WriteAllLines(path, new[] { Id ?? "", X.ToString("R", inv), Y.ToString("R", inv) });
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        // DISPLAY1 / DISPLAY2 may swap after docking. Prefer the monitor's
        // device interface path to the transient graphics adapter name.
        static string Identity(Screen screen)
        {
            var data = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
            return EnumDisplayDevices(screen.DeviceName, 0, ref data, 1) && !String.IsNullOrEmpty(data.Id)
                ? data.Id : screen.DeviceName;
        }

        double ScaleFor(Screen screen)
        {
            var bounds = screen.Bounds;
            IntPtr monitor = MonitorFromPoint(new System.Drawing.Point(bounds.Left + bounds.Width / 2,
                                                bounds.Top + bounds.Height / 2), 2);
            uint x, y;
            if (GetDpiForMonitor(monitor, 0, out x, out y) == 0 && x > 0) return x / 96.0;
            return source.CompositionTarget.TransformToDevice.M11;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            refresh.Stop();
            if (!source.IsDisposed) source.RemoveHook(Message);
        }

        [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(
            string device, uint index, ref DisplayDevice data, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y,
            int cx, int cy, uint flags);
    }
}
