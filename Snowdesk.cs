using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Snowdesk
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            bool created;
            using (System.Threading.Mutex mutex = new System.Threading.Mutex(true, "Local\\Snowdesk.DesktopSnow.v1", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new SnowContext());
            }
        }

        [DllImport("user32.dll", EntryPoint = "SetProcessDpiAwarenessContext")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    }

    internal sealed class SnowContext : ApplicationContext
    {
        private const int Cell = 8;
        private readonly Random _random = new Random();
        private readonly Dictionary<long, SnowSurface> _surfaces = new Dictionary<long, SnowSurface>();
        private readonly List<OverlayForm> _overlays = new List<OverlayForm>();
        private readonly List<Snowflake> _flakes = new List<Snowflake>();
        private readonly List<Snowball> _balls = new List<Snowball>();
        private readonly NotifyIcon _tray;
        private readonly ToolStripMenuItem _pauseItem;
        private readonly ToolStripMenuItem _amountItem;
        private readonly Timer _timer;
        private bool _paused;
        private bool _rolling;
        private bool _heavy;
        private Snowball _held;
        private PointF _grabOffset;
        private float _lastMouseX;
        private float _lastMouseY;

        private int _scanTicks;
        private int _flakeTarget = 150;

        public SnowContext()
        {
            BuildOverlays();
            RefreshSurfaces();
            SeedFlakes();

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem title = new ToolStripMenuItem("雪痕 Snowdesk") { Enabled = false };
            _pauseItem = new ToolStripMenuItem("暂停飘雪") { CheckOnClick = true };
            _pauseItem.Click += delegate { _paused = _pauseItem.Checked; _pauseItem.Text = _paused ? "继续飘雪" : "暂停飘雪"; };
            _amountItem = new ToolStripMenuItem("雪量：标准") { CheckOnClick = true };
            _amountItem.Click += delegate { _heavy = _amountItem.Checked; _flakeTarget = _heavy ? 245 : 150; _amountItem.Text = _heavy ? "雪量：大" : "雪量：标准"; };
            ToolStripMenuItem clear = new ToolStripMenuItem("清除积雪和雪球");
            clear.Click += delegate { _surfaces.Clear(); _balls.Clear(); InvalidateAll(); };
            ToolStripMenuItem exit = new ToolStripMenuItem("退出");
            exit.Click += delegate { ExitThread(); };
            menu.Items.Add(title);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_pauseItem);
            menu.Items.Add(_amountItem);
            menu.Items.Add(clear);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exit);

            _tray = new NotifyIcon();
            _tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            _tray.Text = "雪痕 Snowdesk · 左键拖动雪堆滚雪球";
            _tray.ContextMenuStrip = menu;
            _tray.Visible = true;
            _tray.ShowBalloonTip(4500, "雪痕已启动", "在窗口上沿积雪处按住鼠标左键拖动滚雪球；右键托盘图标可暂停、调雪量或退出。", ToolTipIcon.Info);
            _tray.DoubleClick += delegate { _paused = !_paused; _pauseItem.Checked = _paused; _pauseItem.Text = _paused ? "继续飘雪" : "暂停飘雪"; };

            _timer = new Timer();
            _timer.Interval = 33;
            _timer.Tick += Tick;
            _timer.Start();
        }

        private void BuildOverlays()
        {
            foreach (Screen screen in Screen.AllScreens)
            {
                OverlayForm form = new OverlayForm(this, screen.Bounds);
                _overlays.Add(form);
                form.Show();
                form.SetClickThrough();
            }
        }

        private void SeedFlakes()
        {
            int total = 0;
            foreach (Screen s in Screen.AllScreens) total += s.Bounds.Width * s.Bounds.Height;
            _flakeTarget = Math.Max(80, Math.Min(245, total / 14000));
            for (int i = 0; i < _flakeTarget; i++) AddFlake(true);
        }

        private void AddFlake(bool randomY)
        {
            Rectangle virtualBounds = SystemInformation.VirtualScreen;
            float x = virtualBounds.Left + (float)_random.NextDouble() * virtualBounds.Width;
            float y = randomY ? virtualBounds.Top + (float)_random.NextDouble() * virtualBounds.Height : virtualBounds.Top - 12;
            _flakes.Add(new Snowflake(x, y, 1.1f + (float)_random.NextDouble() * 2.7f, 1.8f + (float)_random.NextDouble() * 2.2f));
        }

        private void Tick(object sender, EventArgs e)
        {
            if (++_scanTicks >= 8) { _scanTicks = 0; RefreshSurfaces(); }
            if (_rolling)
            {
                Point pointer = Cursor.Position;
                if ((Control.MouseButtons & MouseButtons.Left) == 0) EndRoll(pointer);
                else if (pointer.X != _lastMouseX || pointer.Y != _lastMouseY) MoveRoll(pointer);
            }
            foreach (OverlayForm overlay in _overlays) overlay.UpdateFullscreen();
            if (!_paused) Simulate();
            UpdateBalls();

            InvalidateAll();
        }

        private void Simulate()
        {
            while (_flakes.Count < _flakeTarget) AddFlake(false);
            Rectangle vb = SystemInformation.VirtualScreen;
            for (int i = _flakes.Count - 1; i >= 0; i--)
            {
                Snowflake f = _flakes[i];
                f.Phase += 0.07f;
                float oldY = f.Y;
                f.X += f.FromLedge ? f.Drift : (float)Math.Sin(f.Phase) * 0.65f + f.Drift;
                if (f.Delay > 0) { f.Delay--; continue; }
                if (f.FromLedge) f.Speed = Math.Min(60, f.Speed + 1.8f);
                f.Y += f.Speed;
                if (f.X < vb.Left) f.X = vb.Right;
                if (f.X > vb.Right) f.X = vb.Left;

                Snowball caught = _balls.FindLast(ball =>
                    Math.Abs(f.X-ball.X) < ball.Radius && oldY <= ball.Y
                    && (f.X-ball.X)*(f.X-ball.X)+(f.Y-ball.Y)*(f.Y-ball.Y) <= ball.Radius*ball.Radius);
                if (caught != null && f.Contour == null)
                {
                    double area = (0.6 + f.Size * 0.14) * Cell;
                    caught.Radius = (float)Math.Pow(caught.Radius*caught.Radius*caught.Radius
                        + area*3/Math.PI, 1.0/3);
                    _flakes.RemoveAt(i);
                    continue;
                }
                SnowSurface hit = null;
                float hitY = float.MaxValue;
                foreach (SnowSurface s in _surfaces.Values)
                {
                    if (s.Covered((int)f.X) || (f.FromLedge && !s.IsTaskbar) || f.X < s.Bounds.Left || f.X >= s.Bounds.Right) continue;
                    float top = s.TopAt((int)f.X);
                    if (oldY <= top + 1 && f.Y + f.Size >= top && top < hitY)
                    { hit = s; hitY = top; }
                }
                if (hit != null)
                {
                    if (f.Contour != null)
                    {
                        for (int n = 0; n < f.Contour.Length; n++) hit.Add((int)f.X + n * Cell, f.Contour[n]);
                    }
                    else hit.Add((int)f.X, 0.6f + f.Size * 0.14f);
                    _flakes.RemoveAt(i);
                }
                else if (f.Y > vb.Bottom + 8) { _flakes.RemoveAt(i); }
            }
        }

        internal bool IsRolling { get { return _rolling; } }

        private Snowball Root(Snowball ball)
        {
            while (ball.Support != null) ball = ball.Support;
            return ball;
        }

        private bool HasChild(Snowball ball)
        {
            return _balls.Exists(child => child.Support == ball);
        }

        internal void BeginRoll(Point p)
        {
            if (_rolling) return;
            Snowball picked = _balls.FindLast(ball =>
                (p.X - ball.X) * (p.X - ball.X) + (p.Y - ball.Y) * (p.Y - ball.Y)
                    <= (ball.Radius + 3) * (ball.Radius + 3));
            if (picked == null && FindSurface(p.X, p.Y, 3) == null) return;
            if (picked != null)
            {
                Snowball root = Root(picked);
                int count = _balls.FindAll(ball => Root(ball) == root).Count;
                _held = count >= 2 ? root : picked;
                _grabOffset = new PointF(_held.X - p.X, _held.Y - p.Y);
            }
            else
            {
                _held = new Snowball(p.X, p.Y - 6, 6);
                _balls.Add(_held);
                _grabOffset = PointF.Empty;
            }

            _held.Support = null;
            _held.Surface = null;
            _held.FallToGround = false;
            _held.Velocity = 0;
            _rolling = true;
            _lastMouseX = p.X;
            _lastMouseY = p.Y;
        }

        internal void MoveRoll(Point p)
        {
            if (_held == null) return;
            float dx = p.X - _lastMouseX, dy = p.Y - _lastMouseY;
            float travel = (float)Math.Sqrt(dx * dx + dy * dy);
            _held.X = p.X + _grabOffset.X;
            _held.Y = p.Y + _grabOffset.Y;
            int steps = Math.Max(1, (int)Math.Ceiling(travel / 4));
            for (int step = 1; step <= steps; step++)
            {
                float x = _lastMouseX + dx * step / steps + _grabOffset.X;
                float y = _lastMouseY + dy * step / steps + _grabOffset.Y;
                _held.X = x;
                _held.Y = y;
                if (travel > 0.1f) GatherSnow(_held, dx / steps);
            }
            _grabOffset.Y = _held.Y - p.Y;
            _lastMouseX = p.X;
            _lastMouseY = p.Y;
        }

        private void GatherSnow(Snowball ball, float movement)
        {
            if (Math.Abs(movement) < 0.01f) return;
            SnowSurface contact = null;
            float nearest = float.MaxValue;
            foreach (SnowSurface surface in _surfaces.Values)
            {
                if (surface.GrowsDown || surface.Covered((int)ball.X)
                    || ball.X < surface.Bounds.Left || ball.X >= surface.Bounds.Right) continue;
                float distance = Math.Min(Math.Abs(ball.Y + ball.Radius - surface.Bounds.Top),
                    Math.Abs(ball.Y - surface.TopAt((int)ball.X)));
                if (distance <= Math.Max(14, surface.Bounds.Top - surface.TopAt((int)ball.X) + 4)
                    && distance < nearest) { nearest = distance; contact = surface; }
            }
            if (contact == null) return;
            int first = Math.Max(0, (int)Math.Floor((ball.X - ball.Radius - contact.Bounds.Left) / Cell));
            int last = Math.Min(contact.Heights.Length - 1,
                (int)Math.Floor((ball.X + ball.Radius - contact.Bounds.Left) / Cell));
            float area = 0;
            for (int column = first; column <= last; column++)
            {
                int x = contact.Bounds.Left + column * Cell;
                if (contact.Covered(x)) continue;
                area += contact.Heights[column] * Cell;
                contact.Heights[column] = 0;
            }
            // One depth unit of loose snow has four pixels of effective thickness.
            // Compact sphere volume and loose pile volume share the same units.
            ball.Rotation += movement / Math.Max(1, ball.Radius);
            ball.Radius = (float)Math.Pow(ball.Radius * ball.Radius * ball.Radius
                + area * 4 * 3 / (4 * Math.PI), 1.0 / 3);
            ball.Y = contact.Bounds.Top - ball.Radius;
            if (ball != _held)
            {
                ball.Surface = contact.Key;
                ball.Offset = ball.X - contact.Bounds.Left;
            }
        }

        private void AlignStacks()
        {
            foreach (Snowball ball in _balls)
            {
                if (ball.Support == null) continue;
                Snowball root = Root(ball);
                ball.X = root.X;
                float y = root.Y - root.Radius;
                for (Snowball part = ball.Support; part != root; part = part.Support)
                    y -= part.Radius * 2 - 1;
                ball.Y = y - ball.Radius + 1;
            }
        }

        private void ResolveContacts()
        {
            AlignStacks();
            for (int pass = 0; pass < 4; pass++)
            {
                for (int i = 0; i < _balls.Count; i++)
                for (int j = i + 1; j < _balls.Count; j++)
                {
                    Snowball a = _balls[i], b = _balls[j];
                    Snowball ra = Root(a), rb = Root(b);
                    if (ra == rb) continue;
                    float dy = b.Y - a.Y;
                    float sum = a.Radius + b.Radius;
                    if (Math.Abs(dy) >= sum * 0.85f) continue;
                    float dx = b.X - a.X;
                    float required = (float)Math.Sqrt(sum * sum - dy * dy);
                    float penetration = required - Math.Abs(dx);
                    if (penetration <= 0) continue;
                    float direction = dx >= 0 ? 1 : -1;
                    float moveA = ra == _held ? 0 : rb == _held ? 1 : 0.5f;
                    float moveB = 1 - moveA;
                    ShiftRoot(ra, -direction * penetration * moveA);
                    ShiftRoot(rb, direction * penetration * moveB);
                    AlignStacks();
                }
            }
        }

        private void ShiftRoot(Snowball root, float distance)
        {
            if (distance == 0) return;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(distance) / 4));
            float step = distance / steps;
            for (int i = 0; i < steps; i++)
            {
                root.X += step;
                root.Offset += step;
                GatherSnow(root, step);
            }
        }
        internal void EndRoll(Point p)
        {
            if (_held == null) return;
            if (p.X != _lastMouseX || p.Y != _lastMouseY) MoveRoll(p);
            _held = null;
            _rolling = false;
        }

        private SnowSurface FindSurface(int x, int y, int tolerance)
        {
            foreach (SnowSurface s in _surfaces.Values)
            {
                if (s.GrowsDown || s.Covered(x) || x < s.Bounds.Left || x >= s.Bounds.Right) continue;
                float top = s.TopAt(x);
                if (s.Bounds.Top - top >= 1 && y >= top - tolerance && y <= s.Bounds.Top + 4)
                    return s;
            }
            return null;
        }

        private void UpdateBalls()
        {
            List<Snowball> shattered = new List<Snowball>();
            foreach (Snowball ball in _balls)
            {
                if (ball == _held || ball.Support != null) continue;
                SnowSurface surface;
                if (ball.Surface.HasValue && _surfaces.TryGetValue(ball.Surface.Value, out surface)
                    && !surface.GrowsDown && ball.Offset < surface.Bounds.Width)
                {
                    ball.X = surface.Bounds.Left + ball.Offset;
                    ball.Y = surface.Bounds.Top - ball.Radius;
                    continue;
                }

                bool lostLedge = ball.Surface.HasValue;
                ball.Surface = null;
                if (lostLedge) ball.FallToGround = true;
                float oldBottom = ball.Y + ball.Radius;
                ball.Velocity = Math.Min(55, ball.Velocity + 1.8f);
                float nextBottom = oldBottom + ball.Velocity;
                Snowball baseBall = null;
                float landing = float.MaxValue;
                if (!ball.FallToGround && !HasChild(ball))
                {
                    foreach (Snowball other in _balls)
                    {
                        if (other == ball || HasChild(other) || Root(other) == _held
                            || (other.Support != null && other.Support.Support != null)
                            || !Root(other).Surface.HasValue
                            || Math.Abs(other.X - ball.X) >= Math.Max(18, (other.Radius + ball.Radius) * 0.65f)) continue;
                        float top = other.Y - other.Radius + 1;
                        if (oldBottom <= top + Math.Min(16, ball.Radius * 0.6f) && nextBottom >= top && top < landing)
                        {
                            landing = top;
                            baseBall = other;
                        }
                    }
                }

                SnowSurface floor = null;
                foreach (SnowSurface candidate in _surfaces.Values)
                {
                    if (candidate.Covered((int)ball.X) || candidate.GrowsDown || (ball.FallToGround && !candidate.IsTaskbar)
                        || ball.X < candidate.Bounds.Left || ball.X >= candidate.Bounds.Right) continue;
                    float top = candidate.Bounds.Top;
                    if ((oldBottom <= top + 12 || candidate.IsTaskbar) && nextBottom >= top && top < landing)
                    {
                        landing = top;
                        floor = candidate;
                        baseBall = null;
                    }
                }

                if (baseBall != null) ball.Support = baseBall;
                if (floor != null)
                {
                    ball.Surface = floor.Key;
                    ball.Offset = ball.X - floor.Bounds.Left;

                }

                if (landing != float.MaxValue)
                {
                    if (baseBall == null && (ball.FallToGround || ball.Velocity > 15))
                    {
                        foreach (Snowball part in _balls)
                        {
                            if (Root(part) != ball) continue;
                            shattered.Add(part);
                            if (floor != null)
                            {
                                double area = (4 * Math.PI / 3) * part.Radius * part.Radius * part.Radius / 4 * 0.65;
                                int center = Math.Max(0, Math.Min(floor.Heights.Length-1,
                                    (int)(ball.X-floor.Bounds.Left)/Cell));
                                int reach = Math.Max(3, (int)Math.Ceiling(Math.Sqrt(area * 4) / Cell));
                                int first = Math.Max(0, center-reach);
                                int last = Math.Min(floor.Heights.Length-1, center+reach);
                                double totalWeight = 0;
                                for (int n=first;n<=last;n++)
                                    totalWeight += Math.Pow(Math.Cos(Math.Min(1, Math.Abs(n-center)/(reach+1.0))*Math.PI/2), 2);
                                for (int n=first;n<=last;n++)
                                {
                                    double weight = Math.Pow(Math.Cos(Math.Min(1, Math.Abs(n-center)/(reach+1.0))*Math.PI/2), 2);
                                    floor.Heights[n] += (float)(area * weight / totalWeight / Cell);
                                }
                            }
                        }
                        continue;
                    }
                    ball.Y = landing - ball.Radius;
                    ball.Velocity = 0;
                }
                else ball.Y += ball.Velocity;
            }

            foreach (Snowball broken in shattered) _balls.Remove(broken);
            ResolveContacts();
            foreach (Snowball ball in _balls)
                if (ball.Support != null)
                {
                    Snowball root = Root(ball);
                    ball.X = root.X;
                    float y = root.Y - root.Radius;
                    for (Snowball part = ball.Support; part != root; part = part.Support)
                        y -= part.Radius * 2 - 1;
                    ball.Y = y - ball.Radius + 1;
                }
        }

        private void RefreshSurfaces()
        {
            List<Rectangle> occluders = new List<Rectangle>();
            HashSet<long> live = new HashSet<long>();
            foreach (OverlayForm o in _overlays) live.Add(o.Handle.ToInt64());
            EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
                long key = hwnd.ToInt64();
                if (live.Contains(key)) return true;
                StringBuilder name = new StringBuilder(128);
                GetClassName(hwnd, name, name.Capacity);
                string cls = name.ToString();
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") return true;
                uint pid; GetWindowThreadProcessId(hwnd, out pid);
                if (pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return true;
                int ex = GetWindowLong(hwnd, -20);
                if ((ex & 0x80) != 0) return true;
                int cloaked = 0;
                try { DwmGetWindowAttribute(hwnd, 14, out cloaked, sizeof(int)); } catch { }
                if (cloaked != 0) return true;
                RECT r;
                if (!GetWindowRect(hwnd, out r)) return true;
                RECT visible;
                if (DwmGetWindowAttribute(hwnd, 9, out visible, Marshal.SizeOf(typeof(RECT))) == 0)
                    r = visible;
                Rectangle rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (rect.Width < 180 || rect.Height < 90) return true;
                bool intersects = false;
                foreach (Screen screen in Screen.AllScreens) if (screen.Bounds.IntersectsWith(rect)) { intersects = true; break; }
                if (!intersects) return true;
                bool touchesMonitorTop = false;
                foreach (Screen screen in Screen.AllScreens)
                    if (screen.Bounds.IntersectsWith(rect) && rect.Top <= screen.Bounds.Top + 1) { touchesMonitorTop = true; break; }
                live.Add(key);
                SnowSurface surface;
                if (!_surfaces.TryGetValue(key, out surface)) { surface = new SnowSurface(key, rect); SeedSurface(surface); _surfaces[key] = surface; }
                else surface.SetBounds(rect);
                surface.GrowsDown = touchesMonitorTop;
                surface.Occluders = occluders.ToArray();
                occluders.Add(rect);
                return true;
            }, IntPtr.Zero);

            foreach (Screen screen in Screen.AllScreens)
            {
                long key = long.MinValue + screen.GetHashCode();
                live.Add(key);
                Rectangle b = screen.Bounds;
                int baseY = screen.WorkingArea.Bottom;
                if (baseY >= b.Bottom - 2 || baseY < b.Top + 80) baseY = b.Bottom - 2;
                Rectangle task = new Rectangle(b.Left, baseY, b.Width, Math.Max(2, b.Bottom - baseY));
                SnowSurface s;
                if (!_surfaces.TryGetValue(key, out s)) { s = new SnowSurface(key, task); SeedSurface(s); s.IsTaskbar = true; _surfaces[key] = s; }
                else { s.IsTaskbar = true; s.SetBounds(task); }
            }
            List<long> stale = new List<long>();
            foreach (long key in _surfaces.Keys) if (!live.Contains(key)) stale.Add(key);
            foreach (long key in stale)
            {
                SnowSurface lost = _surfaces[key];
                _surfaces.Remove(key);
                if (lost.IsTaskbar) continue;
                for (int i = 0; i < lost.Heights.Length;)
                {
                    int span = lost.Heights.Length - i;
                    float x = lost.Bounds.Left + i * Cell;
                    float[] contour = new float[span];
                    float depth = 0;
                    for (int n = 0; n < span; n++)
                    {
                        contour[n] = lost.Heights[i + n];
                        depth = Math.Max(depth, contour[n]);
                    }
                    if (depth >= 1)
                        _flakes.Add(new Snowflake(x, lost.Bounds.Top - depth, 0, depth)
                        {
                            FromLedge = true, Contour = contour, Delay = 0,
                            Drift = (float)(_random.NextDouble() - 0.5) * 0.8f
                        });
                    i += span;
            }
            }
        }

        private void SeedSurface(SnowSurface surface)
        {
            // Leave a visible, grabbable cap as soon as a window is detected.
            // A 1–3px seed was nearly impossible to hit with the mouse.
            for (int i=0;i<surface.Heights.Length;i++) surface.Heights[i]=6f+(float)_random.NextDouble()*5f;
        }

        internal void Draw(Graphics g, Rectangle monitor)
        {
            // Color-keyed layers must paint opaque pixels; alpha blending against magenta
            // leaves visible pink fringes around the snow.
            g.SmoothingMode = SmoothingMode.None;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.TranslateTransform(-monitor.Left, -monitor.Top);
            foreach (SnowSurface s in _surfaces.Values)
            {
                if (!monitor.IntersectsWith(s.Bounds)) continue;
                GraphicsState state = g.Save();
                foreach (Rectangle cover in s.Occluders) g.ExcludeClip(cover);
                DrawSurface(g, s);
                g.Restore(state);
            }
            using (SolidBrush snow = new SolidBrush(Color.FromArgb(247, 255, 255)))
            using (SolidBrush glint = new SolidBrush(Color.FromArgb(255, 255, 255)))
            {
                foreach (Snowflake f in _flakes)
                {
                    if (f.X < monitor.Left - 4 || f.X > monitor.Right + 4 || f.Y < monitor.Top - 4 || f.Y > monitor.Bottom + 4) continue;
                    if (f.Contour != null)
                    {
                        List<PointF> profile = new List<PointF>();
                        for (int n=0;n<f.Contour.Length;n++)
                            profile.Add(new PointF(f.X+n*Cell,
                                f.Y+f.Size-f.Contour[n]+(float)Math.Sin(n*0.31+f.Phase)*Math.Min(3,f.Speed*0.08f)));
                        profile.Add(new PointF(f.X+f.Contour.Length*Cell,f.Y+f.Size));
                        profile.Add(new PointF(f.X,f.Y+f.Size));
                        g.FillClosedCurve(snow,profile.ToArray(),FillMode.Winding,0.25f);
                    }                    else if (f.FromLedge || f.Size < 2.6f)
                        g.FillRectangle(snow, f.X, f.Y, f.Size, Math.Max(1, f.Size * 0.55f));
                    else
                    {
                        float radius = f.Size;
                        for (int arm = 0; arm < 3; arm++)
                        {
                            double angle = f.Phase * 0.15 + arm * Math.PI / 3;
                            float dx = radius * (float)Math.Cos(angle);
                            float dy = radius * (float)Math.Sin(angle);
                            g.DrawLine(Pens.White, f.X - dx, f.Y - dy, f.X + dx, f.Y + dy);
                        }
                    }
                }
            }
            foreach (Snowball b in _balls)
            {
                Snowball root = Root(b);
                SnowSurface ledge;
                GraphicsState state = g.Save();
                if (root.Surface.HasValue && _surfaces.TryGetValue(root.Surface.Value, out ledge))
                    foreach (Rectangle cover in ledge.Occluders) g.ExcludeClip(cover);
                DrawBall(g, b);
                g.Restore(state);
            }
            DrawSnowmen(g);

            g.ResetTransform();
        }

        private void DrawSurface(Graphics g, SnowSurface s)
        {
            if (s.Bounds.Width < 2) return;
            float direction = s.GrowsDown ? 1f : -1f;
            float lower = s.Bounds.Top + (s.GrowsDown ? 0 : 5);
            using (GraphicsPath profile = new GraphicsPath())
            using (SolidBrush snow = new SolidBrush(Color.FromArgb(246, 252, 255)))
            using (Pen edge = new Pen(Color.FromArgb(222, 237, 244), 1))
            {
                PointF previous = new PointF(s.Bounds.Left, s.Bounds.Top + direction * s.Heights[0]);
                profile.StartFigure();
                for (int i = 1; i < s.Heights.Length; i++)
                {
                    PointF next = new PointF(Math.Min(s.Bounds.Right, s.Bounds.Left + i * Cell),
                        s.Bounds.Top + direction * s.Heights[i]);
                    float mid = (previous.X + next.X) * 0.5f;
                    profile.AddBezier(previous, new PointF(mid, previous.Y), new PointF(mid, next.Y), next);
                    previous = next;
                }
                profile.AddLine(previous, new PointF(s.Bounds.Right, previous.Y));
                using (GraphicsPath fill = (GraphicsPath)profile.Clone())
                {
                    fill.AddLine(s.Bounds.Right, previous.Y, s.Bounds.Right, lower);
                    fill.AddLine(s.Bounds.Right, lower, s.Bounds.Left, lower);
                    fill.CloseFigure();
                    g.FillPath(snow, fill);
                }
                g.DrawPath(edge, profile);
            }
        }
        private void DrawBall(Graphics g, Snowball b)
        {
            if (b.Radius < 2) return;
            float r = b.Radius;
            using (GraphicsPath silhouette = new GraphicsPath())
            {
                PointF[] points = new PointF[64];
                for (int i = 0; i < points.Length; i++)
                {
                    double angle = i * Math.PI * 2 / points.Length;
                    float edge = r * (1 + 0.028f * (float)Math.Sin(i * 2.7) + 0.018f * (float)Math.Cos(i * 1.3));
                    points[i] = new PointF(b.X + edge * (float)Math.Cos(angle), b.Y + edge * (float)Math.Sin(angle));
                }
                silhouette.AddPolygon(points);
                using (PathGradientBrush shading = new PathGradientBrush(silhouette))
                {
                    shading.CenterPoint = new PointF(b.X - r * 0.32f, b.Y - r * 0.4f);
                    shading.CenterColor = Color.FromArgb(255, 255, 252);
                    shading.SurroundColors = new Color[] { Color.FromArgb(202, 220, 228) };
                    shading.FocusScales = new PointF(0.4f, 0.4f);
                    g.FillPath(shading, silhouette);
                }
                Random grain = new Random(731);
                GraphicsState state = g.Save();
                g.SetClip(silhouette, CombineMode.Intersect);
                using (SolidBrush light = new SolidBrush(Color.FromArgb(250, 253, 250)))
                using (SolidBrush dark = new SolidBrush(Color.FromArgb(185, 205, 214)))
                    for (int i = 0; i < Math.Min(5000, r * r * 0.35f); i++)
                    {
                        float x = (float)(grain.NextDouble() * 2 - 1);
                        float y = (float)(grain.NextDouble() * 2 - 1);
                        if (x*x + y*y > 0.96f) continue;
                        float size = Math.Max(0.6f, Math.Min(2.2f, r * 0.045f));
                        g.FillEllipse(i % 3 == 0 ? dark : light, b.X + (x*(float)Math.Cos(b.Rotation)-y*(float)Math.Sin(b.Rotation))*r,
                            b.Y + (x*(float)Math.Sin(b.Rotation)+y*(float)Math.Cos(b.Rotation))*r, size, size);
                    }
                g.Restore(state);
            }
        }
        private void DrawSnowmen(Graphics g)
        {
            foreach (Snowball head in _balls)
            {
                Snowball root = Root(head);
                SnowSurface ledge;
                if (root.Surface.HasValue && _surfaces.TryGetValue(root.Surface.Value, out ledge)
                    && ledge.Covered((int)root.X)) continue;
                Snowball middle = head.Support;
                if (middle == null || HasChild(head)) continue;
                float r = head.Radius;
                float neck = head.Y + r - 2;
                using (SolidBrush hat = new SolidBrush(Color.FromArgb(48, 59, 64)))
                using (SolidBrush ribbon = new SolidBrush(Color.FromArgb(117, 63, 55)))
                using (SolidBrush coal = new SolidBrush(Color.FromArgb(48, 52, 49)))
                using (SolidBrush orange = new SolidBrush(Color.FromArgb(218, 116, 47)))
                using (SolidBrush wool = new SolidBrush(Color.FromArgb(160, 66, 55)))
                using (Pen fold = new Pen(Color.FromArgb(119, 48, 43), Math.Max(1, r * 0.045f)))
                using (Pen branch = new Pen(Color.FromArgb(99, 76, 55), Math.Max(1.3f, r * 0.065f)))
                {
                    g.FillRectangle(hat, head.X-r*0.43f, head.Y-r*1.48f, r*0.86f, r*0.55f);
                    g.FillRectangle(ribbon, head.X-r*0.43f, head.Y-r*1.07f, r*0.86f, r*0.12f);
                    g.FillEllipse(hat, head.X-r*0.68f, head.Y-r*1.02f, r*1.36f, r*0.18f);
                    float eye = Math.Max(2, r*0.105f);
                    g.FillEllipse(coal, head.X-r*0.34f, head.Y-r*0.2f, eye, eye);
                    g.FillEllipse(coal, head.X+r*0.23f, head.Y-r*0.2f, eye, eye);
                    g.FillPolygon(orange, new PointF[] {
                        new PointF(head.X-r*0.03f,head.Y),
                        new PointF(head.X+r*0.39f,head.Y+r*0.1f),
                        new PointF(head.X-r*0.03f,head.Y+r*0.16f) });
                    for (int i=0;i<5;i++)
                    {
                        double angle = (35+i*27)*Math.PI/180;
                        g.FillEllipse(coal, head.X+(float)Math.Cos(angle)*r*0.29f-1,
                            head.Y+r*0.13f+(float)Math.Sin(angle)*r*0.26f, 1.8f, 1.8f);
                    }
                    float width = Math.Min(r*0.65f, middle.Radius*0.65f);
                    g.FillEllipse(wool, head.X-width, neck-r*0.11f, width*2, r*0.3f);
                    g.FillPolygon(wool,new PointF[] {
                        new PointF(head.X+width*0.25f,neck), new PointF(head.X+width*0.65f,neck),
                        new PointF(head.X+width*0.8f,neck+r*0.65f),
                        new PointF(head.X+width*0.3f,neck+r*0.58f) });
                    g.DrawArc(fold,head.X-width,neck-r*0.11f,width*2,r*0.3f,10,160);
                    for(int i=0;i<3;i++)
                        g.FillEllipse(coal,middle.X-1.6f,middle.Y-middle.Radius*0.25f+i*middle.Radius*0.34f,3.2f,3.2f);
                    foreach(int side in new int[]{-1,1})
                    {
                        float x=middle.X+side*middle.Radius*0.86f;
                        float y=middle.Y-middle.Radius*0.12f;
                        float end=x+side*middle.Radius*0.66f;
                        g.DrawLine(branch,x,y,end,y-middle.Radius*0.35f);
                        g.DrawLine(branch,end-side*middle.Radius*0.18f,y-middle.Radius*0.25f,
                            end-side*middle.Radius*0.12f,y-middle.Radius*0.52f);
                    }
                }
            }
        }
        private void InvalidateAll() { foreach (OverlayForm o in _overlays) if (!o.IsDisposed) o.Invalidate(); }

        protected override void ExitThreadCore()
        {
            _timer.Stop();
            _tray.Visible = false;
            _tray.Dispose();
            foreach (OverlayForm o in _overlays) o.Close();
            base.ExitThreadCore();
        }

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

        private sealed class Snowflake
        {
            public float X, Y, Speed, Size, Phase, Drift;
            public bool FromLedge;
            public float[] Contour;
            public int Delay;
            public Snowflake(float x, float y, float speed, float size) { X=x; Y=y; Speed=speed; Size=size; Phase=(float)(x * 0.11); Drift=(float)Math.Sin(y) * 0.25f; }
        }

        private sealed class Snowball
        {
            public float X, Y, Radius, Velocity, Rotation;
            public float Offset;
            public long? Surface;
            public Snowball Support;
            public bool FallToGround;
            public Snowball(float x, float y, float radius) { X=x; Y=y; Radius=radius; }
        }

        private sealed class SnowSurface
        {
            public readonly long Key;
            public Rectangle Bounds;
            public float[] Heights;
            public Rectangle[] Occluders = new Rectangle[0];
            public bool IsTaskbar;
            public bool GrowsDown;
            public SnowSurface(long key, Rectangle bounds) { Key=key; Bounds=bounds; Heights=new float[Math.Max(1,(bounds.Width+Cell-1)/Cell)]; }
            public void SetBounds(Rectangle b)
            {
                if (b.Width != Bounds.Width)
                {
                    float[] old=Heights; float[] next=new float[Math.Max(1,(b.Width+Cell-1)/Cell)];
                    for(int i=0;i<next.Length;i++) { int j=(int)((long)i*old.Length/next.Length); next[i]=old[Math.Min(old.Length-1,j)]; }
                    Heights=next;
                }
                Bounds=b;
            }
            public bool Covered(int x)
            {
                foreach (Rectangle rect in Occluders)
                    if (x >= rect.Left && x < rect.Right && rect.Top <= Bounds.Top + 5 && rect.Bottom > Bounds.Top - 25) return true;
                return false;
            }
            public float TopAt(int x) { int i=Math.Max(0,Math.Min(Heights.Length-1,(x-Bounds.Left)/Cell)); return Bounds.Top+(GrowsDown?Heights[i]:-Heights[i]); }
            public void Add(int x,float amount) { int i=Math.Max(0,Math.Min(Heights.Length-1,(x-Bounds.Left)/Cell)); Heights[i]=Heights[i]+amount; }
            public float Scoop(int x, float amount)
            {
                int i = Math.Max(0, Math.Min(Heights.Length - 1, (x - Bounds.Left) / Cell));
                float collected = Math.Min(Heights[i], amount);
                Heights[i] -= collected;
                return collected;
            }
        }

        private sealed class OverlayForm : Form
        {
            private readonly SnowContext _owner;
            private readonly Rectangle _monitor;
            public OverlayForm(SnowContext owner, Rectangle monitor)
            {
                _owner=owner; _monitor=monitor;
                FormBorderStyle=FormBorderStyle.None;
                StartPosition=FormStartPosition.Manual;
                Bounds=monitor;
                ShowInTaskbar=false;
                TopMost=true;
                BackColor=Color.Magenta;
                TransparencyKey=Color.Magenta;
                DoubleBuffered=true;
            }
            public void SetClickThrough() { SetWindowPos(Handle, new IntPtr(-1), _monitor.X,_monitor.Y,_monitor.Width,_monitor.Height, 0x0010|0x0040); }
            public void UpdateFullscreen()
            {
                IntPtr foreground = GetForegroundWindow();
                RECT r;
                StringBuilder windowClass = new StringBuilder(128);
                GetClassName(foreground, windowClass, windowClass.Capacity);
                string name = windowClass.ToString();
                bool shell = foreground == GetShellWindow() || name == "Progman" || name == "WorkerW"
                    || name == "Shell_TrayWnd" || name == "Shell_SecondaryTrayWnd";
                bool full = !shell && foreground != IntPtr.Zero 
                    && DwmGetWindowAttribute(foreground, 9, out r, Marshal.SizeOf(typeof(RECT))) == 0
                    && r.Left <= _monitor.Left + 2 && r.Top <= _monitor.Top + 2
                    && r.Right >= _monitor.Right - 2
                    && (r.Bottom >= _monitor.Bottom - 2 || IsZoomed(foreground));
                if (full && Visible) Hide();
                else if (!full && !Visible) { Show(); SetClickThrough(); }
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
            [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);

            protected override CreateParams CreateParams
            {
                get { CreateParams cp=base.CreateParams; cp.ExStyle |= 0x00080000|0x00000080|0x08000000; return cp; }
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Color.Magenta);
                _owner.Draw(e.Graphics,_monitor);
            }
            protected override void OnPaintBackground(PaintEventArgs e) { }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                _owner.BeginRoll(PointToScreen(e.Location));
                if (_owner.IsRolling) Capture = true;
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (Capture) _owner.MoveRoll(PointToScreen(e.Location));
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && _owner.IsRolling)
                {
                    _owner.EndRoll(PointToScreen(e.Location));
                    Capture = false;
                }
                base.OnMouseUp(e);
            }
            [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
        }
    }
}
