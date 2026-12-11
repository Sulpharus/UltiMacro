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

    // ---- Auto ad skip block ----

    private static PixelBuffer Blank() => new(64, 48, new byte[64 * 48 * 4]);

    /// <summary>A noise "screen" with an 8×6 "close button" cut out of it as ad.png. The button's centre is 44,33.</summary>
    private static (PixelBuffer Screen, string Dir) AdScreen()
    {
        string dir = Directory.CreateTempSubdirectory("ultimacro").FullName;
        var data = new byte[64 * 48 * 4];
        new Random(21).NextBytes(data);
        var screen = new PixelBuffer(64, 48, data);
        screen.Crop(40, 30, 8, 6).SavePng(Path.Combine(dir, "ad.png"));
        return (screen, dir);
    }

    private static AdSkipStep Ads(int closeAfterMs = 0) =>
        new() { ImagePath = "ad.png", Tolerance = 0, PollMs = 100, CloseAfterMs = closeAfterMs };

    private static List<string> RunAds(Macro macro, Func<PixelBuffer> screen, string dir) =>
        RunWith(macro, Open(), screen, imageDir: dir);

    [Fact]
    public void Ad_skip_closes_an_ad_at_the_first_chance_and_puts_the_cursor_back()
    {
        var (screen, dir) = AdScreen();
        try
        {
            var macro = new Macro { MouseSpeed = 0, Steps = { Ads(), new WaitStep { Ms = 400 } } };
            // One click only: the cooldown keeps it from clicking again while the (static, fake) ad is still "there".
            Assert.Equal(new[] { "move 44,33", "down Left", "up Left", "move 0,0", "release" }, RunAds(macro, () => screen, dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Ad_skip_waits_until_the_ad_has_been_showing_long_enough()
    {
        var (screen, dir) = AdScreen();
        try
        {
            Macro With(int waitMs) => new() { MouseSpeed = 0, Steps = { Ads(closeAfterMs: 300), new WaitStep { Ms = waitMs } } };
            Assert.DoesNotContain("down Left", RunAds(With(150), () => screen, dir));
            Assert.Contains("down Left", RunAds(With(700), () => screen, dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Ad_that_goes_away_before_the_delay_is_left_alone()
    {
        var (screen, dir) = AdScreen();
        try
        {
            int looks = 0;
            var macro = new Macro { MouseSpeed = 0, Steps = { Ads(closeAfterMs: 250), new WaitStep { Ms = 700 } } };
            Assert.DoesNotContain("down Left", RunAds(macro, () => looks++ < 2 ? screen : Blank(), dir)); // gone after two looks
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Ad_skip_gives_up_on_an_ad_that_will_not_close()
    {
        var (screen, dir) = AdScreen();
        try
        {
            var ads = Ads();
            (ads.MaxTries, ads.CooldownMs) = (2, 100);
            var macro = new Macro { MouseSpeed = 0, Steps = { ads, new WaitStep { Ms = 900 } } };
            Assert.Equal(2, RunAds(macro, () => screen, dir).Count(l => l == "down Left"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Ad_skip_does_not_click_while_a_drag_is_held()
    {
        var (screen, dir) = AdScreen();
        try
        {
            var macro = new Macro
            {
                MouseSpeed = 0,
                Steps =
                {
                    new ClickStep { Action = ClickAction.Down, UseCurrentPosition = true },
                    Ads(), new WaitStep { Ms = 300 },
                    new ClickStep { Action = ClickAction.Up, UseCurrentPosition = true },
                    new WaitStep { Ms = 200 },
                },
            };
            // The drag's own down/up come first, with nothing in between; the ad is closed once the button is released.
            Assert.Equal(new[] { "down Left", "up Left", "move 44,33", "down Left", "up Left", "move 0,0", "release" },
                RunAds(macro, () => screen, dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Ad_skip_can_press_a_key_instead_of_clicking()
    {
        var (screen, dir) = AdScreen();
        try
        {
            var ads = Ads();
            (ads.Action, ads.Keys) = (AdAction.PressKey, "Esc");
            var macro = new Macro { MouseSpeed = 0, Steps = { ads, new WaitStep { Ms = 150 } } };
            Assert.Equal(new[] { "key+ 1B", "key- 1B", "release" }, RunAds(macro, () => screen, dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Ad_skip_stop_step_ends_the_watching()
    {
        var (screen, dir) = AdScreen();
        try
        {
            int looks = 0; // blank at the one look before the stop step, an ad afterwards
            var macro = new Macro { MouseSpeed = 0, Steps = { Ads(), new AdSkipStep { Stop = true }, new WaitStep { Ms = 400 } } };
            Assert.DoesNotContain("down Left", RunAds(macro, () => looks++ == 0 ? Blank() : screen, dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Ad_skip_without_a_usable_image_is_reported_at_its_step()
    {
        Assert.Throws<InvalidOperationException>(() => RunWith(new Macro { Steps = { new AdSkipStep() } }, Open()));
        Assert.Throws<FileNotFoundException>(() => RunWith(new Macro { Steps = { new AdSkipStep { ImagePath = "missing.png" } } }, Open()));
    }

    // ---- When ... run macro (event handlers) ----

    private static WatchStep When(int forMs = 0, int cooldown = 0, bool repeat = false) =>
        new() { Condition = ConditionKind.WindowOpen, Window = "Popup", MacroName = "H", PollMs = 100, ForMs = forMs, CooldownMs = cooldown, RepeatWhileTrue = repeat };

    private static List<string> RunEvents(Macro main, Func<string, WindowInfo?> windows, params Step[] handler)
    {
        var h = new Macro { Name = "H", MouseSpeed = 0 };
        foreach (var s in handler) h.Steps.Add(s);
        return RunWith(main, windows, macros: n => n == "H" ? h : null);
    }

    private static int Escs(List<string> log) => log.Count(l => l == "key+ 1B");

    [Fact]
    public void Event_handler_runs_once_per_appearance_and_the_main_macro_carries_on()
    {
        var main = new Macro { MouseSpeed = 0, Steps = { When(), new WaitStep { Ms = 500 }, new KeyStep { Keys = "Enter" } } };
        var log = RunEvents(main, Open("Popup"), new KeyStep { Keys = "Esc" });
        Assert.Equal(1, Escs(log));
        Assert.Contains("key+ 0D", log); // the main macro's own step still ran
    }

    [Fact]
    public void Event_handler_runs_again_for_a_new_appearance()
    {
        long start = Environment.TickCount64;
        // open for 0-250 ms, closed for 250-500 ms, open again after that
        WindowInfo? Windows(string t)
        {
            long ms = Environment.TickCount64 - start;
            return t == "Popup" && (ms < 250 || ms >= 500) ? new WindowInfo(IntPtr.Zero, 0, 0, 10, 10, true) : null;
        }
        var main = new Macro { MouseSpeed = 0, Steps = { When(), new WaitStep { Ms = 900 } } };
        Assert.Equal(2, Escs(RunEvents(main, Windows, new KeyStep { Keys = "Esc" })));
    }

    [Fact]
    public void Event_handler_can_repeat_while_the_event_stays_true()
    {
        var main = new Macro { MouseSpeed = 0, Steps = { When(cooldown: 100, repeat: true), new WaitStep { Ms = 600 } } };
        Assert.True(Escs(RunEvents(main, Open("Popup"), new KeyStep { Keys = "Esc" })) >= 3);
    }

    [Fact]
    public void Event_handler_waits_for_the_event_to_last_long_enough()
    {
        Macro With(int waitMs) => new() { MouseSpeed = 0, Steps = { When(forMs: 400), new WaitStep { Ms = waitMs } } };
        Assert.Equal(0, Escs(RunEvents(With(200), Open("Popup"), new KeyStep { Keys = "Esc" })));
        Assert.Equal(1, Escs(RunEvents(With(800), Open("Popup"), new KeyStep { Keys = "Esc" })));
    }

    [Fact]
    public void A_stop_step_in_a_handler_ends_the_whole_run()
    {
        var main = new Macro { MouseSpeed = 0, Steps = { When(), new WaitStep { Ms = 400 }, new KeyStep { Keys = "Enter" } } };
        Assert.DoesNotContain("key+ 0D", RunEvents(main, Open("Popup"), new StopStep()));
    }

    [Fact]
    public void Event_handler_stop_step_removes_handlers()
    {
        int looks = 0; // the popup shows up only after the first look, which comes before the stop step
        WindowInfo? Windows(string t) => t == "Popup" && looks++ > 0 ? new WindowInfo(IntPtr.Zero, 0, 0, 10, 10, true) : null;
        var main = new Macro { MouseSpeed = 0, Steps = { When(), new WatchStep { Stop = true }, new WaitStep { Ms = 400 } } };
        Assert.Equal(0, Escs(RunEvents(main, Windows, new KeyStep { Keys = "Esc" })));
    }

    [Fact]
    public void Event_handler_with_an_unknown_macro_is_reported_at_its_step()
    {
        var main = new Macro { Steps = { new WatchStep { Condition = ConditionKind.WindowOpen, Window = "x", MacroName = "Nope" } } };
        Assert.Throws<InvalidOperationException>(() => RunWith(main, Open(), macros: _ => null));
    }

    // ---- Further blocks: stable, popups, keep-alive, click all, recovery, watchdog, notify ----

    private static List<string> RunFull(Macro macro, Func<string, WindowInfo?> windows, Func<PixelBuffer>? capture = null,
        Action<WindowInfo>? close = null, Action<string, string, bool, bool>? notify = null, string dir = "")
    {
        var input = new FakeInput();
        MacroRunner.Execute(macro, input, CancellationToken.None, capture: capture, imageDir: dir, cursor: () => (0, 0),
            findWindow: windows, closeWindow: close, notify: notify);
        return input.Log;
    }

    private static Func<PixelBuffer> Noise()
    {
        var rng = new Random(5);
        return () => { var d = new byte[32 * 24 * 4]; rng.NextBytes(d); return new PixelBuffer(32, 24, d); };
    }

    private static Func<PixelBuffer> Still()
    {
        var d = new byte[32 * 24 * 4];
        new Random(6).NextBytes(d);
        var shot = new PixelBuffer(32, 24, d);
        return () => shot;
    }

    [Fact]
    public void Wait_for_page_ready_returns_when_the_screen_is_still_and_times_out_while_it_changes()
    {
        Macro Wait(bool stop) => new() { Steps = { new StableStep { StillMs = 300, TimeoutMs = 800, StopIfTimeout = stop }, new KeyStep { Keys = "Enter" } } };
        Assert.Contains("key+ 0D", RunFull(Wait(true), Open(), Still()));
        Assert.DoesNotContain("key+ 0D", RunFull(Wait(true), Open(), Noise()));   // never settles: the macro stops
        Assert.Contains("key+ 0D", RunFull(Wait(false), Open(), Noise()));        // carry on after the timeout
    }

    [Fact]
    public void Watchdog_ends_the_run_when_the_screen_stops_changing()
    {
        Macro Dog() => new() { Steps = { new WatchdogStep { StuckAfterMs = 400, PollMs = 100 }, new WaitStep { Ms = 1500 } } };
        var e = Assert.Throws<InvalidOperationException>(() => RunFull(Dog(), Open(), Still()));
        Assert.StartsWith("Watchdog", e.Message);
        RunFull(Dog(), Open(), Noise()); // a screen that keeps changing is fine
    }

    [Fact]
    public void Watchdog_stop_step_ends_the_watching()
    {
        var m = new Macro { Steps = { new WatchdogStep { StuckAfterMs = 300, PollMs = 100 }, new WatchdogStep { Stop = true }, new WaitStep { Ms = 800 } } };
        RunFull(m, Open(), Still());
    }

    [Fact]
    public void Popup_closer_closes_matching_windows_and_gives_up_after_the_attempt_limit()
    {
        Macro With(int tries, int cooldown) => new()
        {
            Steps = { new PopupStep { Titles = "Popup; Other", PollMs = 100, MaxTries = tries, CooldownMs = cooldown }, new WaitStep { Ms = 700 } },
        };
        var closed = new List<WindowInfo>();
        RunFull(With(1, 0), Open("Popup"), close: closed.Add);
        Assert.Single(closed);
        closed.Clear();
        RunFull(With(3, 100), Open("Popup"), close: closed.Add);
        Assert.Equal(3, closed.Count);
    }

    [Fact]
    public void Popup_closer_waits_for_the_delay_and_reports_a_missing_title()
    {
        int closes = 0;
        var m = new Macro { Steps = { new PopupStep { Titles = "Popup", CloseAfterMs = 500, PollMs = 100 }, new WaitStep { Ms = 250 } } };
        RunFull(m, Open("Popup"), close: _ => closes++);
        Assert.Equal(0, closes);
        Assert.Throws<InvalidOperationException>(() => RunFull(new Macro { Steps = { new PopupStep() } }, Open()));
    }

    [Fact]
    public void Keep_alive_nudges_the_mouse_or_presses_a_key_at_intervals()
    {
        var nudge = RunFull(new Macro { Steps = { new KeepAliveStep { EveryMs = 200 }, new WaitStep { Ms = 700 } } }, Open());
        Assert.True(nudge.Count(l => l == "move 1,0") >= 2);
        Assert.Contains("move 0,0", nudge); // and back again
        var key = RunFull(new Macro { Steps = { new KeepAliveStep { EveryMs = 200, Action = AliveAction.PressKey, Keys = "Shift" }, new WaitStep { Ms = 500 } } }, Open());
        Assert.Contains("key+ 10", key);
        Assert.DoesNotContain("move 1,0", RunFull(new Macro { Steps = { new KeepAliveStep { EveryMs = 200 }, new KeepAliveStep { Stop = true }, new WaitStep { Ms = 500 } } }, Open()));
    }

    [Fact]
    public void Click_every_match_clicks_each_spot_top_to_bottom()
    {
        var (shot, dir) = AdScreen(); // one 8x6 patch at 40,30
        try
        {
            var data = (byte[])shot.Data.Clone();
            var patch = shot.Crop(40, 30, 8, 6);
            for (int row = 0; row < 6; row++) Buffer.BlockCopy(patch.Data, row * 8 * 4, data, ((5 + row) * 64 + 10) * 4, 8 * 4); // a copy at 10,5
            var screen = new PixelBuffer(64, 48, data);
            var m = new Macro { MouseSpeed = 0, Steps = { new ClickAllStep { ImagePath = "ad.png", Tolerance = 0, PauseMs = 0, AttemptsPerSpot = 1, RestoreCursor = false } } };
            var log = RunFull(m, Open(), () => screen, dir: dir);
            Assert.Equal(new[] { "move 14,8", "down Left", "up Left", "move 44,33", "down Left", "up Left", "release" }, log);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Click_every_match_follows_items_that_vanish_when_clicked()
    {
        var (shot, dir) = AdScreen();
        try
        {
            int looks = 0; // present for the first three looks, then gone: capture, click, capture-after, capture, click, ...
            var m = new Macro { MouseSpeed = 0, Steps = { new ClickAllStep { ImagePath = "ad.png", Tolerance = 0, PauseMs = 0, RestoreCursor = false, MaxClicks = 10 } } };
            // Items that go away change the spot, so they never count as stuck: it keeps clicking until nothing matches.
            var log = RunFull(m, Open(), () => ++looks <= 4 ? (looks % 2 == 1 ? shot : Blank()) : Blank(), dir: dir);
            Assert.Equal(2, log.Count(l => l == "down Left"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Error_recovery_restarts_the_macro_up_to_the_limit()
    {
        RecoverStep Rec(bool restart) => new() { Condition = ConditionKind.WindowOpen, Window = "Err", WaitMs = 0, CooldownMs = 0, PollMs = 100, RestartMacro = restart, MaxRestarts = 2 };
        var e = Assert.Throws<InvalidOperationException>(() =>
            RunFull(new Macro { Steps = { Rec(true), new WaitStep { Ms = 600 } } }, Open("Err")));
        Assert.Contains("Gave up after 2 restarts", e.Message);
        // Without a restart it just carries on, once.
        Assert.Contains("key+ 0D", RunFull(new Macro { Steps = { Rec(false), new WaitStep { Ms = 300 }, new KeyStep { Keys = "Enter" } } }, Open("Err")));
    }

    [Fact]
    public void Error_recovery_runs_the_macro_again_from_the_top_once_the_error_has_gone()
    {
        long start = Environment.TickCount64; // the error shows for the first 250 ms only
        WindowInfo? Windows(string t) => t == "Err" && Environment.TickCount64 - start < 250 ? new WindowInfo(IntPtr.Zero, 0, 0, 10, 10, true) : null;
        var rec = new RecoverStep { Condition = ConditionKind.WindowOpen, Window = "Err", WaitMs = 300, PollMs = 100, MaxRestarts = 3 }; // the wait is the app's start-up time
        var log = RunFull(new Macro { Steps = { new KeyStep { Keys = "Tab" }, rec, new WaitStep { Ms = 500 } } }, Windows);
        Assert.Equal(2, log.Count(l => l == "key+ 09")); // the first step ran again after the restart
    }

    [Fact]
    public void Notify_step_calls_the_notifier()
    {
        var seen = new List<string>();
        RunFull(new Macro { Steps = { new NotifyStep { Title = "T", Message = "Done", Sound = false } } }, Open(),
            notify: (t, m, toast, sound) => seen.Add($"{t}|{m}|{toast}|{sound}"));
        Assert.Equal(new[] { "T|Done|True|False" }, seen);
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

public class BlockTests
{
    [Fact]
    public void Every_catalog_block_makes_fresh_steps_each_time()
    {
        Assert.NotEmpty(BlockCatalog.All);
        foreach (var block in BlockCatalog.All)
        {
            var first = block.Create();
            var second = block.Create();
            Assert.NotEmpty(first);
            Assert.NotSame(first[0], second[0]);
            Assert.False(string.IsNullOrWhiteSpace(block.Description));
        }
    }

    [Fact]
    public void Ad_skip_summary_says_what_it_will_do()
    {
        var ads = new AdSkipStep { ImagePath = "a.png;b.png" };
        Assert.Equal("Auto ad skip (2 images): click at the first chance", ads.Summary);
        (ads.CloseAfterMs, ads.Action, ads.Keys) = (5000, AdAction.PressKey, "Esc");
        Assert.Equal("Auto ad skip (2 images): press Esc after 5000 ms", ads.Summary);
        ads.Stop = true;
        Assert.Equal("Stop watching for ads", ads.Summary);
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
                    new AdSkipStep { ImagePath = "a.png;b.png", CloseAfterMs = 5000, Action = AdAction.PressKey, Keys = "Esc", RegionW = 9, RegionH = 9 },
                    new AdSkipStep { Stop = true },
                    new WatchStep { Condition = ConditionKind.ImageVisible, ImagePath = "a.png", MacroName = "Other", ForMs = 300, RepeatWhileTrue = true },
                    new WatchStep { Stop = true },
                    new RecoverStep { Condition = ConditionKind.WindowOpen, Window = "Err", ProcessName = "app", Path = "C:\\app.exe", MaxRestarts = 2 },
                    new StableStep { StillMs = 500, RegionW = 5, RegionH = 5 }, new PopupStep { Titles = "A;B", CloseAfterMs = 100 },
                    new KeepAliveStep { EveryMs = 5000, Action = AliveAction.PressKey, Keys = "Shift" }, new KeepAliveStep { Stop = true },
                    new ClickAllStep { ImagePath = "a.png", MaxClicks = 3 }, new WatchdogStep { StuckAfterMs = 9000 },
                    new NotifyStep { Message = "hi", Sound = false }, new AdSkipStep { Title = "Dismiss banners", ImagePath = "x.png" },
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
