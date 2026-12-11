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

    /// <summary>Shows a Notify step: title, message, whether to pop up a notification, whether to play a sound. Set by the window.</summary>
    public Action<string, string, bool, bool>? Notifier { get; set; }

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
                    macros: macros, forever: forever, notify: Notifier);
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
        Func<string, WindowInfo?>? findWindow = null, Func<string, Macro?>? macros = null, bool forever = false,
        Action<WindowInfo>? closeWindow = null, Action<string, string, bool, bool>? notify = null)
    {
        if (macro.Steps.Count == 0) return;
        var run = new Run(input, ct, capture ?? ScreenCapture.CaptureVirtualScreen, imageDir,
            cursor ?? RealCursor, new Humanizer(macro.Imperfection, random), macro.MouseSpeed,
            findWindow ?? WindowFinder.Find, macros ?? (_ => null), macro.TargetWindow,
            closeWindow ?? (w => WindowFinder.Close(w.Handle)), notify);
        try
        {
            for (int restarts = 0; ; restarts++)
            {
                try { run.RunMacro(macro, onStep, forever ? 0 : macro.Repeat); break; }
                catch (StopRun) { break; } // an event handler ran a Stop step
                catch (RestartRun r) // Error recovery asked for a fresh start
                {
                    if (restarts >= r.Max) throw new InvalidOperationException($"Gave up after {r.Max} restart{(r.Max == 1 ? "" : "s")}.");
                    input.ReleaseAll();
                    run.Reset();
                }
            }
        }
        finally { input.ReleaseAll(); }
    }

    /// <summary>Thrown to end the whole run from inside an event handler.</summary>
    private sealed class StopRun : Exception;

    /// <summary>Thrown by Error recovery to run the whole macro again from its first step.</summary>
    private sealed class RestartRun(int max) : Exception { public int Max { get; } = max; }

    private static (int X, int Y) RealCursor()
    {
        Native.GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    /// <summary>State shared by the steps of one macro run.</summary>
    private sealed class Run(IInputBackend input, CancellationToken ct, Func<PixelBuffer> capture, string imageDir,
        Func<(int X, int Y)> cursor, Humanizer human, int mouseSpeed,
        Func<string, WindowInfo?> findWindow, Func<string, Macro?> macros, string targetWindow,
        Action<WindowInfo> closeWindow, Action<string, string, bool, bool>? notify)
    {
        private readonly Dictionary<string, PixelBuffer> _needles = new();
        private int _nesting;
        // Auto ad skip: the armed watchers, how many mouse buttons a recorded drag is holding, and re-entry protection.
        private readonly Dictionary<AdSkipStep, Watch> _watches = new();
        private int _held;
        private bool _inGuard;
        // Event handlers ("When ... run macro"): the armed ones with their per-appearance state.
        private readonly Dictionary<WatchStep, Event> _events = new();
        // The other blocks that look at the screen now and then.
        private readonly Dictionary<PopupStep, PopupWatch> _popups = new();
        private readonly Dictionary<KeepAliveStep, Alive> _alive = new();
        private readonly Dictionary<WatchdogStep, Dog> _dogs = new();
        private bool AnyGuards => _watches.Count + _events.Count + _popups.Count + _alive.Count + _dogs.Count > 0;

        /// <summary>Forgets every armed watcher, for a restart from the first step.</summary>
        public void Reset()
        {
            _watches.Clear(); _events.Clear(); _popups.Clear(); _alive.Clear(); _dogs.Clear();
            _held = 0; _inGuard = false; _nesting = 0;
        }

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
                CheckGuards();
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
                    if (s.Action == ClickAction.Down) { input.MouseDown(s.Button); _held++; }
                    else if (s.Action == ClickAction.Up) { input.MouseUp(s.Button); _held = Math.Max(0, _held - 1); }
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
                        Press(vks);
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
                    IdleSleep(human.Time(s.Ms));
                    break;

                case FindImageStep s:
                    return FindImage(s);

                case WaitUntilStep s:
                    var waited = Stopwatch.StartNew();
                    while (!Test(s))
                    {
                        if (s.TimeoutMs > 0 && waited.ElapsedMilliseconds >= s.TimeoutMs) return !s.StopIfTimeout;
                        IdleSleep(100);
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

                case AdSkipStep s:
                    if (s.Stop) _watches.Clear();
                    else Arm(s);
                    break;

                case WatchStep s:
                    if (s.Stop) _events.Clear();
                    else ArmEvent(s);
                    break;

                case StableStep s:
                    return WaitStable(s);

                case PopupStep s:
                    if (s.Stop) _popups.Clear();
                    else if (s.TitleList.Length == 0) throw new InvalidOperationException("Popup closer has no window title yet.");
                    else _popups.TryAdd(s, new PopupWatch(s));
                    break;

                case KeepAliveStep s:
                    if (s.Stop) _alive.Clear();
                    else ArmAlive(s);
                    break;

                case ClickAllStep s:
                    ClickAll(s);
                    break;

                case WatchdogStep s:
                    if (s.Stop) _dogs.Clear();
                    else _dogs.TryAdd(s, new Dog(s, Environment.TickCount64));
                    break;

                case NotifyStep s:
                    notify?.Invoke(s.Title, s.Message, s.Toast, s.Sound);
                    break;

                case LaunchStep s:
                    Launch(s.Path, s.Arguments);
                    break;

                case CloseAppStep s:
                    CloseProcess(s.ProcessName, s.Force);
                    break;
            }
            return true;
        }

        private static void Launch(string path, string args) =>
            Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = true })?.Dispose();

        private static void CloseProcess(string name, bool force)
        {
            foreach (var p in Process.GetProcessesByName(name))
                using (p)
                {
                    p.CloseMainWindow();
                    if (force && !p.WaitForExit(3000)) p.Kill();
                }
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

        /// <summary>The image file with this name, loaded once per run.</summary>
        private PixelBuffer Needle(string name)
        {
            if (_needles.TryGetValue(name, out var needle)) return needle;
            string path = Path.IsPathRooted(name) ? name : Path.Combine(imageDir, name);
            if (!File.Exists(path)) throw new FileNotFoundException($"Image '{name}' not found.");
            return _needles[name] = PixelBuffer.Load(path);
        }

        /// <summary>Looks for the step's image once. Returns the screen position of its centre.</summary>
        private (int X, int Y)? Locate(ImageStep s) => Locate(s, Needle(s.ImagePath), capture());

        /// <summary>Looks for <paramref name="needle"/> on an already captured screen, within the step's region.</summary>
        private (int X, int Y)? Locate(ImageStep s, PixelBuffer needle, PixelBuffer screen)
        {
            if (Slice(s, screen, needle.Width, needle.Height) is not { } slice) return null;
            var (hay, left, top) = slice;
            return ImageMatcher.Find(hay, needle, s.Tolerance) is { } hit
                ? (screen.OriginX + left + hit.X + needle.Width / 2, screen.OriginY + top + hit.Y + needle.Height / 2)
                : null;
        }

        /// <summary>Every place the needle is found in the step's region, as screen positions of their centres, top to bottom.</summary>
        private List<(int X, int Y)> LocateAll(ImageStep s, PixelBuffer needle, PixelBuffer screen)
        {
            if (Slice(s, screen, needle.Width, needle.Height) is not { } slice) return new();
            var (hay, left, top) = slice;
            return ImageMatcher.FindAll(hay, needle, s.Tolerance)
                .Select(hit => (screen.OriginX + left + hit.X + needle.Width / 2, screen.OriginY + top + hit.Y + needle.Height / 2)).ToList();
        }

        /// <summary>The part of a captured screen inside the step's region, or all of it; null when it is smaller than the given size.</summary>
        private (PixelBuffer Hay, int Left, int Top)? Slice(ImageStep s, PixelBuffer screen, int minW, int minH)
        {
            if (s.RegionW <= 0 || s.RegionH <= 0) return (screen, 0, 0);
            var o = Origin();
            int left = Math.Max(0, s.RegionX + o.X - screen.OriginX);
            int top = Math.Max(0, s.RegionY + o.Y - screen.OriginY);
            int right = Math.Min(screen.Width, s.RegionX + o.X - screen.OriginX + s.RegionW);
            int bottom = Math.Min(screen.Height, s.RegionY + o.Y - screen.OriginY + s.RegionH);
            if (right - left < minW || bottom - top < minH) return null;
            return (screen.Crop(left, top, right - left, bottom - top), left, top);
        }

        /// <summary>True when more than half a percent of the sampled pixels differ by more than the tolerance.</summary>
        private static bool Changed(PixelBuffer a, PixelBuffer b, int tolerance)
        {
            if (a.Width != b.Width || a.Height != b.Height) return true;
            byte[] x = a.Data, y = b.Data;
            int differ = 0, sampled = 0;
            for (int i = 0; i < x.Length; i += 16, sampled++) // every fourth pixel is plenty
                if (Math.Abs(x[i] - y[i]) > tolerance || Math.Abs(x[i + 1] - y[i + 1]) > tolerance || Math.Abs(x[i + 2] - y[i + 2]) > tolerance)
                    differ++;
            return sampled > 0 && differ * 200 > sampled;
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
                IdleSleep(200);
            }
        }

        private void Press(int[] vks)
        {
            foreach (int vk in vks) input.KeyDown(vk);
            Sleep(human.Hold());
            foreach (int vk in vks.Reverse()) input.KeyUp(vk);
        }

        // ---- Auto ad skip -----------------------------------------------------------------

        /// <summary>What one Auto ad skip step is tracking: when each of its images was first seen, and how often it was tried.</summary>
        /// <summary>A watcher that is due again at <see cref="NextPoll"/> (a TickCount64 value).</summary>
        private abstract class Polled { public long NextPoll; }

        private sealed class Watch : Polled
        {
            public readonly AdSkipStep Step;
            public readonly PixelBuffer[] Needles;
            public readonly int[] Keys;
            public readonly long[] SeenSince, LastTry; // SeenSince is -1 while the image is not on screen
            public readonly int[] Tries;

            public Watch(AdSkipStep step, PixelBuffer[] needles, int[] keys)
            {
                (Step, Needles, Keys) = (step, needles, keys);
                SeenSince = new long[needles.Length];
                Array.Fill(SeenSince, -1);
                LastTry = new long[needles.Length];
                Tries = new int[needles.Length];
            }
        }

        private void Arm(AdSkipStep s)
        {
            if (_watches.ContainsKey(s)) return; // the macro looped back to this step: keep the timers running
            if (s.Images.Length == 0)
                throw new InvalidOperationException("Auto ad skip has no ad image yet. Capture the ad's close button first.");
            int[] keys = Array.Empty<int>();
            if (s.Action == AdAction.PressKey && !KeyMap.TryParse(s.Keys, out keys))
                throw new FormatException($"Unknown key combination '{s.Keys}'.");
            // Loaded now so a missing file is reported at this step rather than at some random moment later.
            _watches[s] = new Watch(s, s.Images.Select(Needle).ToArray(), keys);
        }

        /// <summary>
        /// Looks for ads if a watcher is due. Called only at idle moments: it is skipped while a drag is held
        /// and while an ad is already being closed.
        /// </summary>
        private void CheckGuards()
        {
            if (!AnyGuards || _inGuard || _held > 0) return;
            long now = Environment.TickCount64;
            Due(_watches.Values, w => w.Step.PollMs, w => Poll(w, now));
            Due(_events.Values, e => e.Step.PollMs, e => PollEvent(e, now));
            Due(_popups.Values, p => p.Step.PollMs, p => PollPopup(p, now));
            Due(_alive.Values, a => a.Step.EveryMs, a => Nudge(a));
            Due(_dogs.Values, d => d.Step.PollMs, d => PollDog(d, now));

            void Due<T>(IEnumerable<T> items, Func<T, int> pollMs, Action<T> poll) where T : Polled
            {
                foreach (var item in items.Where(i => now >= i.NextPoll).ToList())
                {
                    item.NextPoll = now + Math.Max(100, pollMs(item));
                    _inGuard = true;
                    try { poll(item); }
                    finally { _inGuard = false; }
                }
            }
        }

        // ---- Event handlers: "When ... run macro" and Error recovery -----------------------

        private sealed class Event(WatchStep step) : Polled
        {
            public readonly WatchStep Step = step;
            public long TrueSince = -1, LastRun = long.MinValue / 2;
            public bool Handled; // the handler already ran for this appearance
        }

        private void ArmEvent(WatchStep s)
        {
            if (_events.ContainsKey(s)) return; // the macro looped back: keep the state
            if (s is not RecoverStep && macros(s.MacroName) == null)
                throw new InvalidOperationException($"When-handler: macro \"{s.MacroName}\" not found.");
            if (s.UsesImage) Needle(s.ImagePath); // report a missing image here, not at a random moment later
            _events[s] = new Event(s);
        }

        private void PollEvent(Event e, long now)
        {
            var s = e.Step;
            if (!Test(s)) { e.TrueSince = -1; e.Handled = false; return; } // gone: the next appearance counts as new
            if (e.TrueSince < 0) e.TrueSince = now;
            if (now - e.TrueSince < s.ForMs) return;
            if (e.Handled && !s.RepeatWhileTrue) return;
            if (now - e.LastRun < s.CooldownMs) return;
            e.Handled = true;
            try
            {
                if (s is RecoverStep r) { Recover(r); return; }
                if (_nesting >= 16) throw new InvalidOperationException("Macros call each other too deeply (a handler may be running itself).");
                var handler = macros(s.MacroName) ?? throw new InvalidOperationException($"Macro \"{s.MacroName}\" not found.");
                _nesting++;
                try { if (!RunMacro(handler, null, Math.Max(1, handler.Repeat))) throw new StopRun(); }
                finally { _nesting--; }
            }
            finally { e.LastRun = Environment.TickCount64; }
        }

        private void Recover(RecoverStep r)
        {
            if (r.ProcessName.Length > 0) CloseProcess(r.ProcessName, true);
            if (r.Path.Length > 0) Launch(r.Path, r.Arguments);
            Sleep(r.WaitMs);
            if (r.RestartMacro) throw new RestartRun(Math.Max(0, r.MaxRestarts));
        }

        // ---- Auto-close popup windows ------------------------------------------------------

        private sealed class PopupWatch(PopupStep step) : Polled
        {
            public readonly PopupStep Step = step;
            public readonly long[] SeenSince = Enumerable.Repeat(-1L, step.TitleList.Length).ToArray(), LastTry = new long[step.TitleList.Length];
            public readonly int[] Tries = new int[step.TitleList.Length];
        }

        private void PollPopup(PopupWatch p, long now)
        {
            var titles = p.Step.TitleList;
            for (int i = 0; i < titles.Length; i++)
            {
                if (findWindow(titles[i]) is not { } win) { p.SeenSince[i] = -1; p.Tries[i] = 0; continue; }
                if (p.SeenSince[i] < 0) p.SeenSince[i] = now;
                if (now - p.SeenSince[i] < p.Step.CloseAfterMs) continue;
                if (p.Tries[i] >= Math.Max(1, p.Step.MaxTries)) continue;
                if (p.Tries[i] > 0 && now - p.LastTry[i] < p.Step.CooldownMs) continue;
                p.Tries[i]++;
                p.LastTry[i] = now;
                closeWindow(win);
            }
        }

        // ---- Keep session alive ------------------------------------------------------------

        private sealed class Alive(KeepAliveStep step, int[] keys) : Polled
        {
            public readonly KeepAliveStep Step = step;
            public readonly int[] Keys = keys;
        }

        private void ArmAlive(KeepAliveStep s)
        {
            if (_alive.ContainsKey(s)) return;
            int[] keys = Array.Empty<int>();
            if (s.Action == AliveAction.PressKey && !KeyMap.TryParse(s.Keys, out keys))
                throw new FormatException($"Unknown key combination '{s.Keys}'.");
            _alive[s] = new Alive(s, keys) { NextPoll = Environment.TickCount64 + Math.Max(100, s.EveryMs) };
        }

        private void Nudge(Alive a)
        {
            if (a.Step.Action == AliveAction.PressKey) { Press(a.Keys); return; }
            var (x, y) = cursor();
            input.MoveTo(x + 1, y);
            Sleep(30);
            input.MoveTo(x, y);
        }

        // ---- Stuck watchdog ----------------------------------------------------------------

        private sealed class Dog(WatchdogStep step, long since) : Polled
        {
            public readonly WatchdogStep Step = step;
            public long ChangedAt = since;
            public PixelBuffer? Previous;
        }

        private void PollDog(Dog d, long now)
        {
            if (Slice(d.Step, capture(), 1, 1) is not { } slice) return;
            if (d.Previous == null || Changed(d.Previous, slice.Hay, d.Step.Tolerance)) d.ChangedAt = now;
            d.Previous = slice.Hay;
            if (now - d.ChangedAt >= d.Step.StuckAfterMs)
                throw new InvalidOperationException($"Watchdog: the screen has not changed for {(now - d.ChangedAt) / 1000.0:0.#} s.");
        }

        // ---- Wait for page ready, Click every match ----------------------------------------

        private bool WaitStable(StableStep s)
        {
            var clock = Stopwatch.StartNew();
            PixelBuffer? previous = null;
            long stillSince = 0;
            while (true)
            {
                var now = Slice(s, capture(), 1, 1)?.Hay ?? throw new InvalidOperationException("The region to watch is outside the screen.");
                long t = clock.ElapsedMilliseconds;
                if (previous == null || Changed(previous, now, s.Tolerance)) stillSince = t;
                else if (t - stillSince >= s.StillMs) return true;
                previous = now;
                if (s.TimeoutMs > 0 && t >= s.TimeoutMs) return !s.StopIfTimeout;
                IdleSleep(200);
            }
        }

        private void ClickAll(ClickAllStep s)
        {
            var needle = Needle(s.ImagePath);
            var (px, py) = cursor();
            var spots = new List<(int X, int Y, int Idle)>(); // clicked places and how often a click there changed nothing
            for (int clicks = 0; clicks < Math.Max(1, s.MaxClicks); clicks++)
            {
                ct.ThrowIfCancellationRequested();
                var screen = capture();
                (int X, int Y)? next = null;
                int spot = -1;
                foreach (var hit in LocateAll(s, needle, screen))
                {
                    spot = spots.FindIndex(p => Math.Abs(p.X - hit.X) < needle.Width && Math.Abs(p.Y - hit.Y) < needle.Height);
                    if (spot < 0 || spots[spot].Idle < Math.Max(1, s.AttemptsPerSpot)) { next = hit; break; }
                }
                if (next is not { } target) break;

                int cx = target.X - screen.OriginX - needle.Width / 2, cy = target.Y - screen.OriginY - needle.Height / 2;
                var before = screen.Crop(cx, cy, needle.Width, needle.Height);
                var (x, y) = human.Aim(target.X, target.Y);
                Glide(x, y);
                Sleep(human.Time(15));
                Click(s.Button, 1, 0);
                IdleSleep(human.Time(s.PauseMs));

                // A click that changed the spot did something (the item went, or the next one slid in): count it as fresh.
                bool changed = Changed(before, capture().Crop(cx, cy, needle.Width, needle.Height), s.Tolerance);
                int idle = changed ? 0 : (spot >= 0 ? spots[spot].Idle : 0) + 1;
                if (spot >= 0) spots[spot] = (target.X, target.Y, idle); else spots.Add((target.X, target.Y, idle));
            }
            if (s.RestoreCursor) Glide(px, py);
        }

        private void Poll(Watch w, long now)
        {
            var step = w.Step;
            var screen = capture(); // one capture serves every image of this watcher
            for (int i = 0; i < w.Needles.Length; i++)
            {
                if (Locate(step, w.Needles[i], screen) is not { } hit)
                {
                    w.SeenSince[i] = -1; // gone, or closed: the next ad counts as a new one
                    w.Tries[i] = 0;
                    continue;
                }
                if (w.SeenSince[i] < 0) w.SeenSince[i] = now;
                if (now - w.SeenSince[i] < step.CloseAfterMs) continue;                          // not shown long enough yet
                if (w.Tries[i] >= Math.Max(1, step.MaxTries)) continue;                          // gave up on this one
                if (w.Tries[i] > 0 && now - w.LastTry[i] < step.CooldownMs) continue;            // let the last attempt take effect
                w.Tries[i]++;
                w.LastTry[i] = now;
                CloseAd(w, hit);
                return; // the screen has changed; look again on the next poll
            }
        }

        private void CloseAd(Watch w, (int X, int Y) hit)
        {
            if (w.Step.Action == AdAction.PressKey) { Press(w.Keys); return; }
            var (px, py) = cursor();
            var (x, y) = human.Aim(hit.X, hit.Y);
            Glide(x, y);
            Sleep(human.Time(15));
            Click(MouseBtn.Left, 1, 0);
            if (w.Step.RestoreCursor) Glide(px, py);
        }

        /// <summary>A sleep that lets Auto ad skip look at the screen now and then, for waits where the macro is just idling.</summary>
        private void IdleSleep(int ms)
        {
            if (!AnyGuards) { Sleep(ms); return; }
            var clock = Stopwatch.StartNew();
            while (true)
            {
                CheckGuards();
                int left = ms - (int)clock.ElapsedMilliseconds;
                if (left <= 0) return;
                Sleep(Math.Min(left, 50));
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
