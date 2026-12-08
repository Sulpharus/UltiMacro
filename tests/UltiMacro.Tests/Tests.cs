using System.IO;
using UltiMacro.Engine;
using UltiMacro.Input;
using UltiMacro.Models;
using UltiMacro.Vision;
using Xunit;

namespace UltiMacro.Tests;

public class KeyMapTests
{
    [Fact]
    public void Parses_combo_case_insensitively()
    {
        Assert.True(KeyMap.TryParse("ctrl + shift+a", out var vks));
        Assert.Equal(new[] { 0x11, 0x10, 0x41 }, vks);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+Banana")]
    public void Rejects_invalid_combo(string combo) => Assert.False(KeyMap.TryParse(combo, out _));

    [Fact]
    public void Formats_left_right_modifiers_canonically() =>
        Assert.Equal("Ctrl+Shift+C", KeyMap.Format(new[] { 0xA0, 0xA3 }, 0x43));

    [Theory]
    [InlineData(0x0D, 0x28)] // Enter
    [InlineData(0x25, 0x50)] // Left arrow (extended)
    [InlineData(0x11, 0xE0)] // Ctrl
    [InlineData(0x74, 0x3E)] // F5
    [InlineData(0x2E, 0x4C)] // Delete (extended)
    public void Maps_virtual_keys_to_hid_usages(int vk, byte usage) => Assert.Equal(usage, KeyMap.ToHidUsage(vk));
}

public class ImageMatcherTests
{
    private static PixelBuffer Noise(int w, int h)
    {
        var data = new byte[w * h * 4];
        new Random(42).NextBytes(data);
        return new PixelBuffer(w, h, data);
    }

    [Fact]
    public void Finds_exact_region()
    {
        var hay = Noise(64, 48);
        Assert.Equal((20, 10), ImageMatcher.Find(hay, hay.Crop(20, 10, 8, 6), tolerance: 0));
    }

    [Fact]
    public void Tolerance_absorbs_small_colour_shifts()
    {
        var hay = Noise(64, 48);
        var needle = hay.Crop(30, 20, 8, 6);
        for (int i = 0; i < needle.Data.Length; i++) needle.Data[i] = (byte)Math.Min(255, needle.Data[i] + 5);
        Assert.Null(ImageMatcher.Find(hay, needle, tolerance: 0));
        Assert.Equal((30, 20), ImageMatcher.Find(hay, needle, tolerance: 10));
    }

    [Fact]
    public void Returns_null_when_absent() =>
        Assert.Null(ImageMatcher.Find(Noise(64, 48), new PixelBuffer(4, 4, new byte[64]), tolerance: 5));
}

public class RunnerTests
{
    private sealed class FakeInput : IInputBackend
    {
        public List<string> Log { get; } = new();
        public string Name => "Fake";
        public void MoveTo(int x, int y) => Log.Add($"move {x},{y}");
        public void MouseDown(MouseBtn b) => Log.Add($"down {b}");
        public void MouseUp(MouseBtn b) => Log.Add($"up {b}");
        public void Scroll(int clicks) => Log.Add($"scroll {clicks}");
        public void KeyDown(int vk) => Log.Add($"key+ {vk:X2}");
        public void KeyUp(int vk) => Log.Add($"key- {vk:X2}");
        public void TypeText(string text) => Log.Add($"type {text}");
        public void ReleaseAll() => Log.Add("release");
    }

    private static List<string> Run(Macro macro, Func<PixelBuffer>? capture = null, string imageDir = "")
    {
        var input = new FakeInput();
        MacroRunner.Execute(macro, input, CancellationToken.None, capture: capture, imageDir: imageDir);
        return input.Log;
    }

    [Fact]
    public void Key_combo_presses_in_order_and_releases_in_reverse() =>
        Assert.Equal(new[] { "key+ 11", "key+ 43", "key- 43", "key- 11", "release" },
            Run(new Macro { Steps = { new KeyStep { Keys = "Ctrl+C" } } }));

    [Fact]
    public void Spam_click_repeats_and_macro_repeat_multiplies()
    {
        var log = Run(new Macro { Repeat = 2, MouseSpeed = 0, Steps = { new ClickStep { X = 5, Y = 6, Count = 3, IntervalMs = 1 } } });
        Assert.Equal(2, log.Count(l => l == "move 5,6"));
        Assert.Equal(6, log.Count(l => l == "down Left"));
        Assert.Equal(6, log.Count(l => l == "up Left"));
    }

    [Fact]
    public void Cancelling_an_endless_macro_releases_input()
    {
        var input = new FakeInput();
        using var cts = new CancellationTokenSource(150);
        var macro = new Macro { Repeat = 0, Steps = { new KeyStep { Keys = "A" }, new WaitStep { Ms = 20 } } };
        Assert.ThrowsAny<OperationCanceledException>(() => MacroRunner.Execute(macro, input, cts.Token));
        Assert.Equal("release", input.Log[^1]);
    }

    [Fact]
    public void Find_image_clicks_centre_of_match_in_screen_coordinates()
    {
        string dir = Directory.CreateTempSubdirectory("ultimacro").FullName;
        try
        {
            var data = new byte[64 * 48 * 4];
            new Random(7).NextBytes(data);
            var screen = new PixelBuffer(64, 48, data) { OriginX = -100, OriginY = 50 };
            screen.Crop(20, 10, 8, 6).SavePng(Path.Combine(dir, "target.png"));

            var log = Run(new Macro { MouseSpeed = 0, Steps = { new FindImageStep { ImagePath = "target.png", Tolerance = 0 } } }, () => screen, dir);
            Assert.Equal(new[] { "move -76,63", "down Left", "up Left", "release" }, log);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static (int X, int Y)[] Moves(IEnumerable<string> log) => log
        .Where(l => l.StartsWith("move "))
        .Select(l => l[5..].Split(','))
        .Select(p => (int.Parse(p[0]), int.Parse(p[1])))
        .ToArray();

    [Fact]
    public void Move_travels_in_a_straight_line_at_the_macro_speed()
    {
        var input = new FakeInput();
        var macro = new Macro { MouseSpeed = 2000, Steps = { new MoveStep { X = 400, Y = 0 } } };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        MacroRunner.Execute(macro, input, CancellationToken.None, cursor: () => (0, 0));
        var moves = Moves(input.Log);

        Assert.InRange(clock.ElapsedMilliseconds, 180, 600); // 400 px at 2000 px/s = 200 ms
        Assert.True(moves.Length > 4);
        Assert.Equal((400, 0), moves[^1]);
        Assert.All(moves, m => Assert.Equal(0, m.Y));
        Assert.Equal(moves.OrderBy(m => m.X), moves);
    }

    [Fact]
    public void Imperfection_bows_the_path_and_shifts_the_click_slightly()
    {
        var input = new FakeInput();
        var macro = new Macro { MouseSpeed = 4000, Imperfection = 100, Steps = { new ClickStep { X = 400, Y = 0 } } };
        MacroRunner.Execute(macro, input, CancellationToken.None, cursor: () => (0, 0), random: new Random(3));
        var moves = Moves(input.Log);

        Assert.InRange(moves[^1].X, 396, 404);
        Assert.InRange(moves[^1].Y, -4, 4);
        Assert.Contains(moves, m => Math.Abs(m.Y) > 4); // left the straight line on the way
    }

    [Fact]
    public void Recorded_path_replays_every_point_with_its_timing()
    {
        var input = new FakeInput();
        var path = new PathStep { Points = "0,10,10;40,20,15;90,30,30" };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        MacroRunner.Execute(new Macro { Imperfection = 100, Steps = { path } }, input, CancellationToken.None);

        Assert.Equal(new[] { (10, 10), (20, 15), (30, 30) }, Moves(input.Log));
        Assert.InRange(clock.ElapsedMilliseconds, 85, 300);
    }

    // ---- control flow, conditions and windows ----

    private static Func<string, WindowInfo?> Open(params string[] titles) =>
        t => titles.Contains(t) ? new WindowInfo(IntPtr.Zero, 100, 200, 800, 600, true) : null;

    private static List<string> RunWith(Macro macro, Func<string, WindowInfo?> windows, Func<PixelBuffer>? capture = null,
        Func<string, Macro?>? macros = null, string imageDir = "")
    {
        var input = new FakeInput();
        MacroRunner.Execute(macro, input, CancellationToken.None, capture: capture, imageDir: imageDir,
            cursor: () => (0, 0), findWindow: windows, macros: macros);
        return input.Log;
    }

    private static Macro Branching() => new()
    {
        Steps =
        {
            new IfStep { Condition = ConditionKind.WindowOpen, Window = "Mail" }, new KeyStep { Keys = "A" },
            new ElseStep(), new KeyStep { Keys = "B" },
            new EndStep(), new KeyStep { Keys = "C" },
        },
    };

    [Fact]
    public void If_runs_its_branch_and_skips_the_else() =>
        Assert.Equal(new[] { "key+ 41", "key- 41", "key+ 43", "key- 43", "release" }, RunWith(Branching(), Open("Mail")));

    [Fact]
    public void Else_runs_when_the_condition_fails() =>
        Assert.Equal(new[] { "key+ 42", "key- 42", "key+ 43", "key- 43", "release" }, RunWith(Branching(), Open()));

    [Fact]
    public void Counted_loop_repeats_its_body_and_starts_over_on_each_macro_repeat()
    {
        var macro = new Macro { Repeat = 2, Steps = { new LoopStep { Count = 3 }, new ScrollStep { Clicks = 1 }, new EndStep() } };
        Assert.Equal(6, RunWith(macro, Open()).Count(l => l == "scroll 1"));
    }

    [Fact]
    public void Break_leaves_an_endless_loop_from_inside_an_if()
    {
        var macro = new Macro
        {
            Steps =
            {
                new LoopStep { Mode = LoopMode.Forever },
                    new ScrollStep { Clicks = 1 },
                    new IfStep { Condition = ConditionKind.WindowClosed, Window = "Mail" }, new BreakStep(), new EndStep(),
                    new ScrollStep { Clicks = 9 },
                new EndStep(),
                new KeyStep { Keys = "A" },
            },
        };
        Assert.Equal(new[] { "scroll 1", "key+ 41", "key- 41", "release" }, RunWith(macro, Open()));
    }

    [Fact]
    public void While_loop_runs_until_the_pixel_changes_colour()
    {
        // Pixel 3,2 is #FF8000 for the first two looks at the screen, then black.
        int looks = 0;
        PixelBuffer Screen()
        {
            var data = new byte[8 * 8 * 4];
            if (looks++ < 2) { int i = (2 * 8 + 3) * 4; data[i] = 0x00; data[i + 1] = 0x80; data[i + 2] = 0xFF; }
            return new PixelBuffer(8, 8, data);
        }
        var loop = new LoopStep { Mode = LoopMode.While, Condition = ConditionKind.PixelMatches, X = 3, Y = 2, Color = "#FF8000", Tolerance = 0 };
        var macro = new Macro { Steps = { loop, new ScrollStep { Clicks = 1 }, new EndStep() } };
        Assert.Equal(new[] { "scroll 1", "scroll 1", "release" }, RunWith(macro, Open(), Screen));
    }

    [Fact]
    public void Disabled_steps_are_skipped_and_stop_ends_all_repeats()
    {
        var macro = new Macro
        {
            Repeat = 3,
            Steps = { new KeyStep { Keys = "A", Enabled = false }, new KeyStep { Keys = "B" }, new StopStep(), new KeyStep { Keys = "C" } },
        };
        Assert.Equal(new[] { "key+ 42", "key- 42", "release" }, RunWith(macro, Open()));
    }

    [Fact]
    public void Target_window_makes_positions_relative_to_it()
    {
        var macro = new Macro { MouseSpeed = 0, TargetWindow = "Mail", Steps = { new ClickStep { X = 5, Y = 6 } } };
        Assert.Equal("move 105,206", RunWith(macro, Open("Mail"))[0]);
        Assert.Throws<InvalidOperationException>(() => RunWith(macro, Open()));
    }

    [Fact]
    public void Search_region_limits_where_an_image_is_found()
    {
        string dir = Directory.CreateTempSubdirectory("ultimacro").FullName;
        try
        {
            // The same 8×6 patch appears twice: at 5,5 and at 40,30.
            var data = new byte[64 * 48 * 4];
            new Random(11).NextBytes(data);
            var screen = new PixelBuffer(64, 48, data);
            var patch = screen.Crop(5, 5, 8, 6);
            for (int row = 0; row < 6; row++) Buffer.BlockCopy(patch.Data, row * 8 * 4, data, ((30 + row) * 64 + 40) * 4, 8 * 4);
            patch.SavePng(Path.Combine(dir, "p.png"));

            var find = new FindImageStep { ImagePath = "p.png", Tolerance = 0, OnFound = FoundAction.Move, TimeoutMs = 0 };
            var macro = new Macro { MouseSpeed = 0, Steps = { find } };
            Assert.Equal("move 9,8", RunWith(macro, Open(), () => screen, imageDir: dir)[0]);

            (find.RegionX, find.RegionY, find.RegionW, find.RegionH) = (36, 26, 20, 16);
            Assert.Equal("move 44,33", RunWith(macro, Open(), () => screen, imageDir: dir)[0]);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Run_macro_step_runs_the_named_macro_in_place()
    {
        var sub = new Macro { Name = "Sub", Steps = { new KeyStep { Keys = "B" } } };
        var macro = new Macro { Steps = { new KeyStep { Keys = "A" }, new RunMacroStep { MacroName = "Sub" }, new KeyStep { Keys = "C" } } };
        var log = RunWith(macro, Open(), macros: name => name == "Sub" ? sub : null);
        Assert.Equal(new[] { "key+ 41", "key- 41", "key+ 42", "key- 42", "key+ 43", "key- 43", "release" }, log);
    }

    [Fact]
    public void Wait_until_gives_up_after_its_timeout()
    {
        var wait = new WaitUntilStep { Condition = ConditionKind.WindowOpen, Window = "Mail", TimeoutMs = 150 };
        var macro = new Macro { Steps = { wait, new KeyStep { Keys = "A" } } };
        Assert.Equal(new[] { "release" }, RunWith(macro, Open()));
        wait.StopIfTimeout = false;
        Assert.Contains("key+ 41", RunWith(macro, Open()));
    }

    [Fact]
    public void Unclosed_block_is_reported_instead_of_run()
    {
        var macro = new Macro { Steps = { new IfStep { Condition = ConditionKind.WindowOpen, Window = "Mail" }, new KeyStep { Keys = "A" } } };
        Assert.Throws<FormatException>(() => RunWith(macro, Open("Mail")));
    }

    [Fact]
    public void Depths_indent_block_bodies()
    {
        Step[] steps = { new LoopStep(), new IfStep(), new WaitStep(), new ElseStep(), new WaitStep(), new EndStep(), new EndStep(), new WaitStep() };
        Assert.Equal(new[] { 0, 1, 2, 1, 2, 1, 0, 0 }, Blocks.Depths(steps));
    }

    [Fact]
    public void Missing_image_stops_macro_when_configured()
    {
        string dir = Directory.CreateTempSubdirectory("ultimacro").FullName;
        try
        {
            new PixelBuffer(4, 4, Enumerable.Repeat((byte)200, 64).ToArray()).SavePng(Path.Combine(dir, "t.png"));
            var blank = new PixelBuffer(32, 32, new byte[32 * 32 * 4]);
            var macro = new Macro { Steps = { new FindImageStep { ImagePath = "t.png", TimeoutMs = 0 }, new KeyStep { Keys = "A" } } };
            Assert.Equal(new[] { "release" }, Run(macro, () => blank, dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class RecorderTests
{
    [Fact]
    public void Records_movement_then_click_with_waits()
    {
        var r = new Recorder();
        for (int i = 0; i <= 10; i++) r.OnMove(100 + i * 10, 50, 100 + i * 10); // 100 ms sweep to x=200
        r.OnButtonDown(MouseBtn.Left, 200, 50, 300);
        r.OnMove(201, 50, 320);                                                  // tremor while pressed
        r.OnButtonUp(MouseBtn.Left, 201, 50, 350);
        r.OnKeyPress("Ctrl+V", 900);

        Assert.Equal(new[]
        {
            "Mouse path: 11 points over 100 ms", "Wait 100 ms", "Left click at 200, 50", "Wait 550 ms", "Press Ctrl+V",
        }, r.Steps().Select(s => s.Summary));
    }

    [Fact]
    public void Records_a_drag_as_down_path_up()
    {
        var r = new Recorder();
        r.OnButtonDown(MouseBtn.Left, 10, 10, 0);
        for (int i = 1; i <= 5; i++) r.OnMove(10 + i * 20, 10, i * 10);
        r.OnButtonUp(MouseBtn.Left, 110, 10, 60);

        var steps = r.Steps();
        Assert.Equal(new[] { typeof(ClickStep), typeof(PathStep), typeof(ClickStep) }, steps.Select(s => s.GetType()));
        Assert.Equal(ClickAction.Down, ((ClickStep)steps[0]).Action);
        Assert.Equal(ClickAction.Up, ((ClickStep)steps[2]).Action);
        Assert.Equal((110, 10), ((PathStep)steps[1]).Parsed()[^1] is var p ? (p.X, p.Y) : default);
    }

    [Fact]
    public void Stop_drops_the_trailing_movement_and_merges_typing()
    {
        var r = new Recorder();
        r.Start(null, mergeTyping: true); // installs real hooks briefly; events below are fed in by hand
        r.OnKeyPress("Shift+H", 100);
        r.OnKeyPress("I", 250);
        r.OnKeyPress("Space", 400);
        r.OnKeyPress("2", 500);
        r.OnKeyPress("Enter", 700);
        for (int i = 0; i <= 10; i++) r.OnMove(i * 10, 0, 2000 + i * 10); // reaching for the stop button

        Assert.Equal(new[] { "Type \"Hi 2\"", "Wait 200 ms", "Press Enter" }, r.Stop().Select(s => s.Summary));
    }

    [Fact]
    public void A_single_key_or_a_shortcut_is_not_turned_into_text()
    {
        var steps = new List<Step> { new KeyStep { Keys = "A" }, new WaitStep { Ms = 50 }, new KeyStep { Keys = "Ctrl+S" }, new KeyStep { Keys = "B" } };
        Assert.Equal(new[] { "Press A", "Wait 50 ms", "Press Ctrl+S", "Press B" }, Recorder.MergeTyping(steps).Select(s => s.Summary));
    }
}

public class TriggerTests
{
    [Fact]
    public void Window_trigger_fires_once_when_the_window_appears()
    {
        var macro = new Macro { Trigger = TriggerKind.WindowAppears, TriggerValue = "Mail" };
        var watcher = new TriggerWatcher();
        bool open = true;
        List<Macro> Poll() => watcher.Poll(new[] { macro }, DateTime.Now, _ => open, _ => false);

        Assert.Empty(Poll());            // already open when first seen
        open = false; Assert.Empty(Poll());
        open = true; Assert.Single(Poll());
        Assert.Empty(Poll());            // still open: no second start
    }

    [Fact]
    public void Daily_trigger_fires_once_in_its_minute()
    {
        var macro = new Macro { Trigger = TriggerKind.DailyAt, TriggerValue = "08:30" };
        var watcher = new TriggerWatcher();
        List<Macro> At(int h, int m, int s) => watcher.Poll(new[] { macro }, new DateTime(2026, 1, 1, h, m, s), _ => false, _ => false);

        Assert.Empty(At(8, 29, 59));
        Assert.Single(At(8, 30, 0));
        Assert.Empty(At(8, 30, 1));
        Assert.Empty(At(8, 31, 0));
    }
}

public class StoreTests
{
    [Fact]
    public void Round_trips_macros_with_every_step_type()
    {
        string dir = Directory.CreateTempSubdirectory("ultimacro").FullName;
        try
        {
            var store = new Store(dir);
            store.Load();
            store.Macros.Add(new Macro
            {
                Name = "Demo", Hotkey = "Ctrl+Alt+1", Repeat = 0,
                Steps =
                {
                    new ClickStep { Button = MouseBtn.Right, X = 1, Y = 2, Count = 9 }, new MoveStep { X = 3 }, new ScrollStep(),
                    new PathStep { Points = "0,1,2;8,3,4" }, new ClickStep { Action = ClickAction.Down },
                    new KeyStep { Keys = "Enter" }, new TextStep { Text = "hi" }, new WaitStep { Ms = 7 },
                    new FindImageStep { ImagePath = "a.png", OnFound = FoundAction.Move }, new LaunchStep { Path = "notepad" },
                    new CloseAppStep { ProcessName = "notepad", Force = true },
                    new LoopStep { Mode = LoopMode.While, Condition = ConditionKind.PixelDiffers, X = 4, Y = 5, Color = "#102030" },
                    new IfStep { Condition = ConditionKind.ImageVisible, ImagePath = "a.png", RegionW = 10, RegionH = 10 },
                    new BreakStep(), new ElseStep(), new WaitUntilStep { Condition = ConditionKind.WindowFocused, Window = "Mail" },
                    new EndStep(), new EndStep(), new FocusWindowStep { Window = "Mail" }, new RunMacroStep { MacroName = "Other" },
                    new StopStep { Enabled = false },
                },
            });
            store.Settings.UseHid = true;
            store.Save();

            var loaded = new Store(dir);
            loaded.Load();
            var macro = Assert.Single(loaded.Macros);
            Assert.Equal("Ctrl+Alt+1", macro.Hotkey);
            Assert.Equal(store.Macros[0].Steps.Select(s => s.Summary), macro.Steps.Select(s => s.Summary));
            Assert.True(loaded.Settings.UseHid);
            Assert.False(macro.Steps[^1].Enabled);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Export_and_import_carry_the_macro_and_its_images()
    {
        string from = Directory.CreateTempSubdirectory("ultimacro").FullName, to = Directory.CreateTempSubdirectory("ultimacro").FullName;
        try
        {
            var source = new Store(from);
            source.Load();
            new PixelBuffer(2, 2, new byte[16]).SavePng(Path.Combine(source.ImageDir, "mail.png"));
            var macro = new Macro { Name = "Inbox", Steps = { new FindImageStep { ImagePath = "mail.png" }, new WaitStep { Ms = 9 } } };
            string file = Path.Combine(from, "inbox.ultimacro");
            source.Export(macro, file);

            var target = new Store(to);
            target.Load();
            var imported = target.Import(file);
            Assert.Same(imported, Assert.Single(target.Macros));
            Assert.Equal(macro.Steps.Select(s => s.Summary), imported.Steps.Select(s => s.Summary));
            Assert.True(File.Exists(Path.Combine(target.ImageDir, "mail.png")));
        }
        finally { Directory.Delete(from, true); Directory.Delete(to, true); }
    }
}
