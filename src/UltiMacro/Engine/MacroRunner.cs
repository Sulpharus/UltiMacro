using System.Diagnostics;
using UltiMacro.Input;
using UltiMacro.Models;
using UltiMacro.Vision;

namespace UltiMacro.Engine;

public sealed class MacroRunner
{
    private CancellationTokenSource? _cts;

    public Macro? Current { get; private set; }
    public bool IsRunning => Current != null;

    /// <summary>Raised on a worker thread with the index of the step about to run.</summary>
    public event Action<Macro, int>? StepStarted;
    /// <summary>Raised on a worker thread when a run ends, with a status message.</summary>
    public event Action<Macro, string>? Finished;

    /// <param name="macros">Looks up a macro by name for "Run macro" steps.</param>
    /// <param name="forever">Repeat until stopped, whatever the macro's repeat count says.</param>
    public void Start(Macro macro, IInputBackend input, string imageDir, Func<string, Macro?>? macros = null, bool forever = false)
    {
        if (IsRunning) return;
        var cts = _cts = new CancellationTokenSource();
        Current = macro;
        Task.Run(() =>
        {
            string message = "Finished";
            try
            {
                Execute(macro, input, cts.Token, i => StepStarted?.Invoke(macro, i), imageDir: imageDir,
                    macros: macros, forever: forever);
            }
            catch (OperationCanceledException) { message = "Stopped"; }
            catch (Exception e) { message = "Error: " + e.Message; }
            finally
            {
                Current = null;
                cts.Dispose();
                Finished?.Invoke(macro, message);
            }
        });
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <param name="cursor">Where the pointer currently is; defaults to the real cursor.</param>
    /// <param name="random">Source of imperfection; pass a seeded one for repeatable runs.</param>
    /// <param name="findWindow">Finds a window by part of its title; defaults to the real desktop.</param>
    public static void Execute(Macro macro, IInputBackend input, CancellationToken ct,
        Action<int>? onStep = null, Func<PixelBuffer>? capture = null, string imageDir = "",
        Func<(int X, int Y)>? cursor = null, Random? random = null,
        Func<string, WindowInfo?>? findWindow = null, Func<string, Macro?>? macros = null, bool forever = false)
    {
        if (macro.Steps.Count == 0) return;
        var run = new Run(input, ct, capture ?? ScreenCapture.CaptureVirtualScreen, imageDir,
            cursor ?? RealCursor, new Humanizer(macro.Imperfection, random), macro.MouseSpeed,
            findWindow ?? WindowFinder.Find, macros ?? (_ => null), macro.TargetWindow);
        try { run.RunMacro(macro, onStep, forever ? 0 : macro.Repeat); }
        finally { input.ReleaseAll(); }
    }

    private static (int X, int Y) RealCursor()
    {
        Native.GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    /// <summary>State shared by the steps of one macro run.</summary>
    private sealed class Run(IInputBackend input, CancellationToken ct, Func<PixelBuffer> capture, string imageDir,
        Func<(int X, int Y)> cursor, Humanizer human, int mouseSpeed,
        Func<string, WindowInfo?> findWindow, Func<string, Macro?> macros, string targetWindow)
    {
        private readonly Dictionary<string, PixelBuffer> _needles = new();
        private int _nesting;

        /// <summary>Runs a macro's step list <paramref name="repeat"/> times (0 = until stopped). False ends the whole run.</summary>
        public bool RunMacro(Macro macro, Action<int>? onStep, int repeat)
        {
            var steps = macro.Steps.ToArray(); // snapshot: the UI may edit the list while we run
            for (int rep = 0; repeat <= 0 || rep < repeat; rep++)
                if (!RunList(steps, onStep)) return false;
            return true;
        }

        /// <summary>Runs the steps once, following If / Else / Loop / End.</summary>
        private bool RunList(Step[] all, Action<int>? onStep)
        {
            int[] index = Enumerable.Range(0, all.Length).Where(i => all[i].Enabled).ToArray();
            Step[] steps = index.Select(i => all[i]).ToArray();
            var map = Blocks.Match(steps);
            var passes = new int[steps.Length]; // completed passes of each counted loop

            for (int pc = 0; pc < steps.Length;)
            {
                ct.ThrowIfCancellationRequested();
                onStep?.Invoke(index[pc]);
                switch (steps[pc])
                {
                    case IfStep s:
                        pc = Test(s) ? pc + 1 : (map.Else[pc] >= 0 ? map.Else[pc] : map.Close[pc]) + 1;
                        break;
                    case ElseStep: // reached only by running off the end of the "if" branch
                        pc = map.Close[pc] + 1;
                        break;
                    case LoopStep s:
                        bool again = s.Mode switch
                        {
                            LoopMode.Count => passes[pc] < s.Count,
                            LoopMode.While => Test(s),
                            _ => true,
                        };
                        if (again) { passes[pc]++; pc++; }
                        else { passes[pc] = 0; pc = map.Close[pc] + 1; }
                        break;
                    case EndStep:
                        pc = steps[map.Open[pc]] is LoopStep ? map.Open[pc] : pc + 1;
                        break;
                    case BreakStep:
                        int loop = map.Parent[pc];
                        while (loop >= 0 && steps[loop] is not LoopStep) loop = map.Parent[loop];
                        if (loop < 0) throw new FormatException("\"Leave the loop\" is not inside a loop.");
                        passes[loop] = 0;
                        pc = map.Close[loop] + 1;
                        break;
                    case StopStep:
                        return false;
                    default:
                        if (!Execute(steps[pc])) return false;
                        pc++;
                        break;
                }
            }
            return true;
        }

        /// <summary>Runs one step. Returns false when the macro should end early.</summary>
        private bool Execute(Step step)
        {
            switch (step)
            {
                case ClickStep s:
                    if (!s.UseCurrentPosition)
                    {
                        var o = Origin();
                        // Only plain clicks get aim variation: drags must land exactly where recorded.
                        var (x, y) = s.Action == ClickAction.Click ? human.Aim(s.X + o.X, s.Y + o.Y) : (s.X + o.X, s.Y + o.Y);
                        Glide(x, y);
                        Sleep(human.Time(15));
                    }
                    if (s.Action == ClickAction.Down) input.MouseDown(s.Button);
                    else if (s.Action == ClickAction.Up) input.MouseUp(s.Button);
                    else Click(s.Button, s.Count, s.IntervalMs);
                    break;

                case MoveStep s:
                    var mo = Origin();
                    Glide(s.X + mo.X, s.Y + mo.Y);
                    break;

                case PathStep s:
                    var po = Origin();
                    var clock = Stopwatch.StartNew();
                    foreach (var (t, x, y) in s.Parsed())
                    {
                        Sleep(t - (int)clock.ElapsedMilliseconds);
                        input.MoveTo(x + po.X, y + po.Y);
                    }
                    break;

                case ScrollStep s:
                    input.Scroll(s.Clicks);
                    break;

                case KeyStep s:
                    if (!KeyMap.TryParse(s.Keys, out int[] vks)) throw new FormatException($"Unknown key combination '{s.Keys}'.");
                    for (int c = 0; c < Math.Max(1, s.Count); c++)
                    {
                        if (c > 0) Sleep(human.Time(s.IntervalMs));
                        foreach (int vk in vks) input.KeyDown(vk);
                        Sleep(human.Hold());
                        foreach (int vk in vks.Reverse()) input.KeyUp(vk);
                    }
                    break;

                case TextStep s:
                    if (!human.Active) input.TypeText(s.Text);
                    else
                        foreach (char c in s.Text) // one character at a time, with uneven gaps
                        {
                            input.TypeText(c.ToString());
                            Sleep(human.Time(70));
                        }
                    break;

                case WaitStep s:
                    Sleep(human.Time(s.Ms));
                    break;

                case FindImageStep s:
                    return FindImage(s);

                case WaitUntilStep s:
                    var waited = Stopwatch.StartNew();
                    while (!Test(s))
                    {
                        if (s.TimeoutMs > 0 && waited.ElapsedMilliseconds >= s.TimeoutMs) return !s.StopIfTimeout;
                        Sleep(100);
                    }
                    break;

                case FocusWindowStep s:
                    if (findWindow(s.Window) is not { } target) throw new InvalidOperationException($"Window \"{s.Window}\" not found.");
                    if (target.Handle != IntPtr.Zero) WindowFinder.Focus(target.Handle);
                    Sleep(150); // give the window time to come forward before input is sent
                    break;

                case RunMacroStep s:
                    var sub = macros(s.MacroName) ?? throw new InvalidOperationException($"Macro \"{s.MacroName}\" not found.");
                    if (_nesting >= 16) throw new InvalidOperationException("Macros call each other too deeply (a macro may be running itself).");
                    _nesting++;
                    bool carryOn = RunMacro(sub, null, Math.Max(1, sub.Repeat));
                    _nesting--;
                    return carryOn;

                case LaunchStep s:
                    Process.Start(new ProcessStartInfo(s.Path, s.Arguments) { UseShellExecute = true })?.Dispose();
                    break;

                case CloseAppStep s:
                    foreach (var p in Process.GetProcessesByName(s.ProcessName))
                        using (p)
                        {
                            p.CloseMainWindow();
                            if (s.Force && !p.WaitForExit(3000)) p.Kill();
                        }
                    break;
            }
            return true;
        }

        /// <summary>Screen position that the macro's coordinates are measured from.</summary>
        private (int X, int Y) Origin()
        {
            if (targetWindow.Length == 0) return (0, 0);
            return findWindow(targetWindow) is { } w ? (w.X, w.Y)
                : throw new InvalidOperationException($"Target window \"{targetWindow}\" not found.");
        }

        private bool Test(ConditionStep c)
        {
            switch (c.Condition)
            {
                case ConditionKind.ImageVisible: return Locate(c) != null;
                case ConditionKind.ImageMissing: return Locate(c) == null;
                case ConditionKind.WindowOpen: return findWindow(c.Window) != null;
                case ConditionKind.WindowClosed: return findWindow(c.Window) == null;
                case ConditionKind.WindowFocused: return findWindow(c.Window)?.Focused == true;
            }

            string hex = c.Color.Trim().TrimStart('#');
            if (hex.Length != 6 || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int rgb))
                throw new FormatException($"'{c.Color}' is not a colour like #1A2B3C.");
            var screen = capture();
            var o = Origin();
            int x = c.X + o.X - screen.OriginX, y = c.Y + o.Y - screen.OriginY;
            bool match = false;
            if (x >= 0 && y >= 0 && x < screen.Width && y < screen.Height)
            {
                int i = (y * screen.Width + x) * 4; // BGRX
                match = Math.Abs(screen.Data[i] - (rgb & 0xFF)) <= c.Tolerance
                     && Math.Abs(screen.Data[i + 1] - ((rgb >> 8) & 0xFF)) <= c.Tolerance
                     && Math.Abs(screen.Data[i + 2] - (rgb >> 16)) <= c.Tolerance;
            }
            return match == (c.Condition == ConditionKind.PixelMatches);
        }

        /// <summary>Looks for the step's image once. Returns the screen position of its centre.</summary>
        private (int X, int Y)? Locate(ImageStep s)
        {
            if (!_needles.TryGetValue(s.ImagePath, out var needle))
            {
                string path = Path.IsPathRooted(s.ImagePath) ? s.ImagePath : Path.Combine(imageDir, s.ImagePath);
                if (!File.Exists(path)) throw new FileNotFoundException($"Image '{s.ImagePath}' not found.");
                _needles[s.ImagePath] = needle = PixelBuffer.Load(path);
            }

            var screen = capture();
            var hay = screen;
            int left = 0, top = 0;
            if (s.RegionW > 0 && s.RegionH > 0)
            {
                var o = Origin();
                left = Math.Max(0, s.RegionX + o.X - screen.OriginX);
                top = Math.Max(0, s.RegionY + o.Y - screen.OriginY);
                int right = Math.Min(screen.Width, s.RegionX + o.X - screen.OriginX + s.RegionW);
                int bottom = Math.Min(screen.Height, s.RegionY + o.Y - screen.OriginY + s.RegionH);
                if (right - left < needle.Width || bottom - top < needle.Height) return null;
                hay = screen.Crop(left, top, right - left, bottom - top);
            }
            return ImageMatcher.Find(hay, needle, s.Tolerance) is { } hit
                ? (screen.OriginX + left + hit.X + needle.Width / 2, screen.OriginY + top + hit.Y + needle.Height / 2)
                : null;
        }

        /// <summary>
        /// Moves the cursor to a point at the macro's mouse speed. Exact runs travel a straight line at
        /// constant speed; with imperfection the path bows sideways and eases in and out.
        /// </summary>
        private void Glide(int x, int y)
        {
            var (sx, sy) = cursor();
            double dx = x - sx, dy = y - sy, distance = Math.Sqrt(dx * dx + dy * dy);
            if (mouseSpeed > 0 && distance >= 2)
            {
                int duration = human.Time((int)(distance / mouseSpeed * 1000));
                // Control point of a quadratic Bézier, pushed perpendicular to the line of travel.
                double bow = human.Curve();
                double cx = sx + dx / 2 - dy * bow, cy = sy + dy / 2 + dx * bow;
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < duration)
                {
                    double t = human.Ease((double)clock.ElapsedMilliseconds / duration), u = 1 - t;
                    input.MoveTo((int)Math.Round(u * u * sx + 2 * u * t * cx + t * t * x),
                                 (int)Math.Round(u * u * sy + 2 * u * t * cy + t * t * y));
                    Sleep(8);
                }
            }
            input.MoveTo(x, y);
        }

        private bool FindImage(FindImageStep s)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                if (Locate(s) is { } hit)
                {
                    var (x, y) = human.Aim(hit.X, hit.Y);
                    if (s.OnFound != FoundAction.Nothing) { Glide(x, y); Sleep(human.Time(15)); }
                    if (s.OnFound == FoundAction.Click) Click(MouseBtn.Left, 1, 0);
                    return true;
                }
                if (clock.ElapsedMilliseconds >= s.TimeoutMs) return !s.StopIfNotFound;
                Sleep(200);
            }
        }

        private void Click(MouseBtn button, int count, int intervalMs)
        {
            for (int c = 0; c < Math.Max(1, count); c++)
            {
                if (c > 0) Sleep(human.Time(intervalMs));
                input.MouseDown(button);
                Sleep(human.Hold());
                input.MouseUp(button);
            }
        }

        private void Sleep(int ms)
        {
            if (ms > 0 && ct.WaitHandle.WaitOne(ms)) throw new OperationCanceledException(ct);
            ct.ThrowIfCancellationRequested();
        }
    }
}
