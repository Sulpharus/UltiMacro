using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace UltiMacro.Models;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);
        OnChanged();
    }

    protected void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected virtual void OnChanged() { }
}

public enum MouseBtn { Left, Right, Middle }
public enum FoundAction { Click, Move, Nothing }
/// <summary>Down and Up exist so recorded drags can be replayed.</summary>
public enum ClickAction { Click, Down, Up }

public enum ConditionKind { ImageVisible, ImageMissing, PixelMatches, PixelDiffers, WindowOpen, WindowClosed, WindowFocused }
public enum LoopMode { Count, While, Forever }
/// <summary>Toggle starts and stops on each press; Hold runs for as long as the key is held down.</summary>
public enum HotkeyMode { Toggle, Hold }
public enum TriggerKind { None, DailyAt, WindowAppears, ImageAppears }
/// <summary>What Auto ad skip does once an ad has been on screen long enough.</summary>
public enum AdAction { Click, PressKey }
/// <summary>What Keep session alive does to show the computer is in use.</summary>
public enum AliveAction { NudgeMouse, PressKey }

/// <summary>Enum value lists for ComboBox ItemsSource bindings.</summary>
public static class Enums
{
    public static MouseBtn[] Buttons { get; } = Enum.GetValues<MouseBtn>();
    public static FoundAction[] FoundActions { get; } = Enum.GetValues<FoundAction>();
    public static ClickAction[] ClickActions { get; } = Enum.GetValues<ClickAction>();
    public static ConditionKind[] Conditions { get; } = Enum.GetValues<ConditionKind>();
    public static LoopMode[] LoopModes { get; } = Enum.GetValues<LoopMode>();
    public static HotkeyMode[] HotkeyModes { get; } = Enum.GetValues<HotkeyMode>();
    public static TriggerKind[] Triggers { get; } = Enum.GetValues<TriggerKind>();
    public static AdAction[] AdActions { get; } = Enum.GetValues<AdAction>();
    public static AliveAction[] AliveActions { get; } = Enum.GetValues<AliveAction>();
}

public interface IHasPosition
{
    int X { get; set; }
    int Y { get; set; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ClickStep), "click")]
[JsonDerivedType(typeof(MoveStep), "move")]
[JsonDerivedType(typeof(PathStep), "path")]
[JsonDerivedType(typeof(ScrollStep), "scroll")]
[JsonDerivedType(typeof(KeyStep), "key")]
[JsonDerivedType(typeof(TextStep), "text")]
[JsonDerivedType(typeof(WaitStep), "wait")]
[JsonDerivedType(typeof(FindImageStep), "findImage")]
[JsonDerivedType(typeof(LaunchStep), "launch")]
[JsonDerivedType(typeof(CloseAppStep), "closeApp")]
[JsonDerivedType(typeof(IfStep), "if")]
[JsonDerivedType(typeof(ElseStep), "else")]
[JsonDerivedType(typeof(LoopStep), "loop")]
[JsonDerivedType(typeof(EndStep), "end")]
[JsonDerivedType(typeof(BreakStep), "break")]
[JsonDerivedType(typeof(StopStep), "stop")]
[JsonDerivedType(typeof(WaitUntilStep), "waitUntil")]
[JsonDerivedType(typeof(FocusWindowStep), "focusWindow")]
[JsonDerivedType(typeof(RunMacroStep), "runMacro")]
[JsonDerivedType(typeof(AdSkipStep), "adSkip")]
[JsonDerivedType(typeof(WatchStep), "watch")]
[JsonDerivedType(typeof(RecoverStep), "recover")]
[JsonDerivedType(typeof(StableStep), "stable")]
[JsonDerivedType(typeof(PopupStep), "popup")]
[JsonDerivedType(typeof(KeepAliveStep), "keepAlive")]
[JsonDerivedType(typeof(ClickAllStep), "clickAll")]
[JsonDerivedType(typeof(WatchdogStep), "watchdog")]
[JsonDerivedType(typeof(NotifyStep), "notify")]
public abstract class Step : Observable
{
    private bool _enabled = true; private int _indent;
    [JsonIgnore] public abstract string Summary { get; }
    /// <summary>Short tag shown beside the step in the list.</summary>
    [JsonIgnore] public abstract string Kind { get; }
    /// <summary>Macro-block steps get the accent colour in the step list.</summary>
    [JsonIgnore] public virtual bool IsBlock => false;
    /// <summary>Disabled steps stay in the list but are skipped when the macro runs.</summary>
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    /// <summary>Display indent in pixels, set by the editor from the If/Loop nesting.</summary>
    [JsonIgnore] public int Indent { get => _indent; set => Set(ref _indent, value); }
    protected override void OnChanged() => Raise(nameof(Summary));
}

/// <summary>Shared by steps that look for an image, optionally inside a region of the screen.</summary>
public abstract class ImageStep : Step
{
    private string _image = ""; private int _tolerance = 20, _rx, _ry, _rw, _rh;
    /// <summary>PNG file name inside the data\images folder, or an absolute path.</summary>
    public string ImagePath { get => _image; set => Set(ref _image, value); }
    /// <summary>Allowed per-channel colour difference, 0-255.</summary>
    public int Tolerance { get => _tolerance; set => Set(ref _tolerance, value); }
    /// <summary>Search region; a zero width or height searches the whole screen.</summary>
    public int RegionX { get => _rx; set => Set(ref _rx, value); }
    public int RegionY { get => _ry; set => Set(ref _ry, value); }
    public int RegionW { get => _rw; set => Set(ref _rw, value); }
    public int RegionH { get => _rh; set => Set(ref _rh, value); }
    protected string ImageText => (ImagePath.Length == 0 ? "(none)" : ImagePath) + (RegionW > 0 && RegionH > 0 ? " in region" : "");
}

/// <summary>A test against the screen or the open windows, shared by If, Loop and Wait until.</summary>
public abstract class ConditionStep : ImageStep, IHasPosition
{
    private ConditionKind _condition; private int _x, _y; private string _color = "#FFFFFF", _window = "";
    public ConditionKind Condition
    {
        get => _condition;
        set { Set(ref _condition, value); Raise(nameof(UsesImage)); Raise(nameof(UsesPixel)); Raise(nameof(UsesWindow)); }
    }
    /// <summary>Pixel position for the pixel conditions.</summary>
    public int X { get => _x; set => Set(ref _x, value); }
    public int Y { get => _y; set => Set(ref _y, value); }
    /// <summary>Expected pixel colour as #RRGGBB.</summary>
    public string Color { get => _color; set => Set(ref _color, value); }
    /// <summary>Part of a window title, matched case-insensitively.</summary>
    public string Window { get => _window; set => Set(ref _window, value); }

    [JsonIgnore] public bool UsesImage => Condition is ConditionKind.ImageVisible or ConditionKind.ImageMissing;
    [JsonIgnore] public bool UsesPixel => Condition is ConditionKind.PixelMatches or ConditionKind.PixelDiffers;
    [JsonIgnore] public bool UsesWindow => !UsesImage && !UsesPixel;

    protected string Describe() => Condition switch
    {
        ConditionKind.ImageVisible => $"image {ImageText} is visible",
        ConditionKind.ImageMissing => $"image {ImageText} is not visible",
        ConditionKind.PixelMatches => $"pixel {X}, {Y} is {Color}",
        ConditionKind.PixelDiffers => $"pixel {X}, {Y} is not {Color}",
        ConditionKind.WindowOpen => $"window \"{Window}\" is open",
        ConditionKind.WindowClosed => $"window \"{Window}\" is not open",
        _ => $"window \"{Window}\" is focused",
    };
}

/// <summary>Runs the steps up to the matching Else or End only when the condition holds.</summary>
public sealed class IfStep : ConditionStep
{
    [JsonIgnore] public override string Kind => "If";
    [JsonIgnore] public override string Summary => "If " + Describe();
}

public sealed class ElseStep : Step
{
    [JsonIgnore] public override string Kind => "Else";
    [JsonIgnore] public override string Summary => "Else";
}

/// <summary>Repeats the steps up to the matching End.</summary>
public sealed class LoopStep : ConditionStep
{
    [JsonIgnore] public override string Kind => "Loop";
    private LoopMode _mode; private int _count = 5;
    public LoopMode Mode { get => _mode; set => Set(ref _mode, value); }
    public int Count { get => _count; set => Set(ref _count, value); }
    [JsonIgnore] public override string Summary => Mode switch
    {
        LoopMode.Count => $"Repeat {Count} times",
        LoopMode.While => "Repeat while " + Describe(),
        _ => "Repeat until stopped",
    };
}

/// <summary>Closes the nearest open If or Loop.</summary>
public sealed class EndStep : Step
{
    [JsonIgnore] public override string Kind => "End";
    [JsonIgnore] public override string Summary => "End";
}

public sealed class BreakStep : Step
{
    [JsonIgnore] public override string Kind => "Break";
    [JsonIgnore] public override string Summary => "Leave the loop";
}

public sealed class StopStep : Step
{
    [JsonIgnore] public override string Kind => "Stop";
    [JsonIgnore] public override string Summary => "Stop the macro";
}

public sealed class WaitUntilStep : ConditionStep
{
    [JsonIgnore] public override string Kind => "Until";
    private int _timeout = 10000; private bool _stop = true;
    /// <summary>How long to wait; 0 waits without limit.</summary>
    public int TimeoutMs { get => _timeout; set => Set(ref _timeout, value); }
    public bool StopIfTimeout { get => _stop; set => Set(ref _stop, value); }
    [JsonIgnore] public override string Summary => "Wait until " + Describe() + (StopIfTimeout ? "" : "  (continue on timeout)");
}

public sealed class FocusWindowStep : Step
{
    [JsonIgnore] public override string Kind => "Focus";
    private string _window = "";
    /// <summary>Part of the window title, matched case-insensitively.</summary>
    public string Window { get => _window; set => Set(ref _window, value); }
    [JsonIgnore] public override string Summary => $"Focus window \"{Window}\"";
}

public sealed class RunMacroStep : Step
{
    [JsonIgnore] public override string Kind => "Run";
    private string _macro = "";
    public string MacroName { get => _macro; set => Set(ref _macro, value); }
    [JsonIgnore] public override string Summary => $"Run macro \"{MacroName}\"";
}

/// <summary>
/// Macro block "Auto ad skip". From this step on, the run keeps an eye out for popup ads and closes them.
/// It only acts while the macro is idle (between steps and during waits), so it never cuts into a click or a drag.
/// A second step with <see cref="Stop"/> set ends the watching early; otherwise it lasts until the macro ends.
/// </summary>
public sealed class AdSkipStep : ImageStep
{
    [JsonIgnore] public override string Kind => "Ads";
    [JsonIgnore] public override bool IsBlock => true;
    private bool _stop, _restore = true; private AdAction _action; private string _keys = "Esc";
    private int _after, _poll = 1000, _cooldown = 2000, _tries = 3;

    /// <summary>Ends the watching started by an earlier Auto ad skip step instead of starting it.</summary>
    public bool Stop { get => _stop; set => Set(ref _stop, value); }
    /// <summary>Name shown in the step list; blocks built on this step (such as the cookie banner one) set their own.</summary>
    public string Title { get => _title; set => Set(ref _title, value); }
    private string _title = "Auto ad skip";
    /// <summary>How long an ad must have been showing before it is closed. 0 closes it at the first chance.</summary>
    public int CloseAfterMs { get => _after; set => Set(ref _after, value); }
    /// <summary>How often the screen is checked.</summary>
    public int PollMs { get => _poll; set => Set(ref _poll, value); }
    /// <summary>Pause before trying again when an ad is still there after a close attempt.</summary>
    public int CooldownMs { get => _cooldown; set => Set(ref _cooldown, value); }
    /// <summary>Close attempts per ad; after that the ad is left alone until it has gone and a new one shows up.</summary>
    public int MaxTries { get => _tries; set => Set(ref _tries, value); }
    public AdAction Action { get => _action; set => Set(ref _action, value); }
    /// <summary>Key combination pressed when <see cref="Action"/> is PressKey, e.g. Esc.</summary>
    public string Keys { get => _keys; set => Set(ref _keys, value); }
    /// <summary>Move the cursor back to where it was after clicking an ad.</summary>
    public bool RestoreCursor { get => _restore; set => Set(ref _restore, value); }

    /// <summary>The close-button images to watch for; <see cref="ImageStep.ImagePath"/> holds their file names separated by ';'.</summary>
    [JsonIgnore] public string[] Images => ImagePath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [JsonIgnore] public override string Summary
    {
        get
        {
            if (Stop) return "Stop watching for ads";
            int n = Images.Length;
            string what = Action == AdAction.Click ? "click" : "press " + Keys;
            string when = CloseAfterMs <= 0 ? "at the first chance" : $"after {CloseAfterMs} ms";
            return $"{Title} ({n} image{(n == 1 ? "" : "s")}): {what} {when}";
        }
    }
}

/// <summary>
/// Macro block "When … run macro": an event handler. From this step on, whenever its condition becomes true
/// (an image or window appears, a pixel changes colour...) the named macro runs as a sub-loop, then the main macro carries on.
/// Like Auto ad skip it only acts while the main macro is idle. A second step with <see cref="Stop"/> set removes all handlers.
/// </summary>
public class WatchStep : ConditionStep
{
    [JsonIgnore] public override string Kind => "When";
    [JsonIgnore] public override bool IsBlock => true;
    private bool _stop, _repeat; private string _macro = "";
    private int _for, _poll = 1000, _cooldown = 5000;

    public bool Stop { get => _stop; set => Set(ref _stop, value); }
    /// <summary>Macro that handles the event.</summary>
    public string MacroName { get => _macro; set => Set(ref _macro, value); }
    /// <summary>The condition must have held this long before the handler runs (0 = at once).</summary>
    public int ForMs { get => _for; set => Set(ref _for, value); }
    public int PollMs { get => _poll; set => Set(ref _poll, value); }
    /// <summary>Minimum time between two runs of the handler.</summary>
    public int CooldownMs { get => _cooldown; set => Set(ref _cooldown, value); }
    /// <summary>Run again every cooldown while the condition stays true; otherwise once per appearance.</summary>
    public bool RepeatWhileTrue { get => _repeat; set => Set(ref _repeat, value); }

    [JsonIgnore] public override string Summary => Stop ? "Stop all event handlers"
        : $"When {Describe()}{(ForMs > 0 ? $" for {ForMs} ms" : "")}: run \"{MacroName}\"";
}

/// <summary>
/// Macro block "Error recovery": a When-handler whose reaction is built in. When the error condition shows up it closes the
/// app, starts it again and either carries on or runs the whole macro again from the top.
/// </summary>
public sealed class RecoverStep : WatchStep
{
    [JsonIgnore] public override string Kind => "Recover";
    [JsonIgnore] public override bool IsBlock => true;
    private string _process = "", _path = "", _args = ""; private int _wait = 5000, _max = 3; private bool _restart = true;
    /// <summary>Process to close, as in Close app. Empty skips closing.</summary>
    public string ProcessName { get => _process; set => Set(ref _process, value); }
    /// <summary>Program to start again. Empty skips starting.</summary>
    public string Path { get => _path; set => Set(ref _path, value); }
    public string Arguments { get => _args; set => Set(ref _args, value); }
    /// <summary>Time the app gets to come up before the macro goes on.</summary>
    public int WaitMs { get => _wait; set => Set(ref _wait, value); }
    /// <summary>Run the macro again from its first step afterwards (otherwise it carries on where it was).</summary>
    public bool RestartMacro { get => _restart; set => Set(ref _restart, value); }
    /// <summary>Restarts allowed in one run, so a permanent fault cannot loop forever.</summary>
    public int MaxRestarts { get => _max; set => Set(ref _max, value); }

    [JsonIgnore] public override string Summary =>
        $"When {Describe()}: restart {(ProcessName.Length > 0 ? ProcessName : Path.Length > 0 ? System.IO.Path.GetFileName(Path) : "nothing")}{(RestartMacro ? " and the macro" : "")}";
}

/// <summary>Macro block "Wait for page ready": waits until a region of the screen has stopped changing.</summary>
public sealed class StableStep : ImageStep
{
    [JsonIgnore] public override string Kind => "Stable";
    [JsonIgnore] public override bool IsBlock => true;
    private int _still = 1000, _timeout = 30000; private bool _stop = true;
    /// <summary>How long the region must stay unchanged.</summary>
    public int StillMs { get => _still; set => Set(ref _still, value); }
    /// <summary>Give up after this long; 0 waits without limit.</summary>
    public int TimeoutMs { get => _timeout; set => Set(ref _timeout, value); }
    public bool StopIfTimeout { get => _stop; set => Set(ref _stop, value); }
    [JsonIgnore] public override string Summary =>
        $"Wait until {(RegionW > 0 && RegionH > 0 ? "the region" : "the screen")} is still for {StillMs} ms";
}

/// <summary>Macro block "Auto-close popup windows": closes windows whose title contains one of the given texts.</summary>
public sealed class PopupStep : Step
{
    [JsonIgnore] public override string Kind => "Popup";
    [JsonIgnore] public override bool IsBlock => true;
    private bool _stop; private string _titles = ""; private int _after, _poll = 1000, _cooldown = 2000, _tries = 3;
    public bool Stop { get => _stop; set => Set(ref _stop, value); }
    /// <summary>Parts of window titles, separated by ';'.</summary>
    public string Titles { get => _titles; set => Set(ref _titles, value); }
    public int CloseAfterMs { get => _after; set => Set(ref _after, value); }
    public int PollMs { get => _poll; set => Set(ref _poll, value); }
    public int CooldownMs { get => _cooldown; set => Set(ref _cooldown, value); }
    public int MaxTries { get => _tries; set => Set(ref _tries, value); }
    [JsonIgnore] public string[] TitleList => Titles.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    [JsonIgnore] public override string Summary => Stop ? "Stop closing popup windows"
        : $"Close windows titled {string.Join(" / ", TitleList.Select(t => $"\"{t}\""))}{(CloseAfterMs > 0 ? $" after {CloseAfterMs} ms" : "")}";
}

/// <summary>Macro block "Keep session alive": from here on, now and then shows the computer is in use.</summary>
public sealed class KeepAliveStep : Step
{
    [JsonIgnore] public override string Kind => "Alive";
    [JsonIgnore] public override bool IsBlock => true;
    private bool _stop; private int _every = 60000; private AliveAction _action; private string _keys = "Shift";
    public bool Stop { get => _stop; set => Set(ref _stop, value); }
    public int EveryMs { get => _every; set => Set(ref _every, value); }
    public AliveAction Action { get => _action; set => Set(ref _action, value); }
    /// <summary>Key combination for the PressKey action. A modifier on its own does nothing visible.</summary>
    public string Keys { get => _keys; set => Set(ref _keys, value); }
    [JsonIgnore] public override string Summary => Stop ? "Stop keeping the session alive"
        : $"Keep session alive: {(Action == AliveAction.NudgeMouse ? "nudge the mouse" : "press " + Keys)} every {EveryMs / 1000.0:0.#} s";
}

/// <summary>Macro block "Click every match": clicks each place the image is found, top to bottom.</summary>
public sealed class ClickAllStep : ImageStep
{
    [JsonIgnore] public override string Kind => "Click all";
    [JsonIgnore] public override bool IsBlock => true;
    private MouseBtn _button; private int _max = 20, _pause = 400, _attempts = 2; private bool _restore = true;
    public MouseBtn Button { get => _button; set => Set(ref _button, value); }
    /// <summary>Clicks in total, as a safety limit.</summary>
    public int MaxClicks { get => _max; set => Set(ref _max, value); }
    /// <summary>Time to let the screen react after each click.</summary>
    public int PauseMs { get => _pause; set => Set(ref _pause, value); }
    /// <summary>Clicks that change nothing at the same spot before it is skipped. A click that changes the spot (the item went, the next one slid up) does not count.</summary>
    public int AttemptsPerSpot { get => _attempts; set => Set(ref _attempts, value); }
    public bool RestoreCursor { get => _restore; set => Set(ref _restore, value); }
    [JsonIgnore] public override string Summary => $"Click every {ImageText} (up to {MaxClicks})";
}

/// <summary>Macro block "Stuck watchdog": ends the run with an error if the screen stops changing.</summary>
public sealed class WatchdogStep : ImageStep
{
    [JsonIgnore] public override string Kind => "Guard";
    [JsonIgnore] public override bool IsBlock => true;
    private bool _stop; private int _stuck = 60000, _poll = 1000;
    public bool Stop { get => _stop; set => Set(ref _stop, value); }
    /// <summary>The screen (or region) may stay unchanged this long before the run is ended.</summary>
    public int StuckAfterMs { get => _stuck; set => Set(ref _stuck, value); }
    public int PollMs { get => _poll; set => Set(ref _poll, value); }
    [JsonIgnore] public override string Summary => Stop ? "Stop the watchdog"
        : $"Watchdog: stop if {(RegionW > 0 && RegionH > 0 ? "the region" : "the screen")} is still for {StuckAfterMs / 1000.0:0.#} s";
}

/// <summary>Macro block "Notify": a tray notification and/or a sound.</summary>
public sealed class NotifyStep : Step
{
    [JsonIgnore] public override string Kind => "Notify";
    [JsonIgnore] public override bool IsBlock => true;
    private string _title = "UltiMacro", _message = "Macro finished."; private bool _toast = true, _sound = true;
    public string Title { get => _title; set => Set(ref _title, value); }
    public string Message { get => _message; set => Set(ref _message, value); }
    public bool Toast { get => _toast; set => Set(ref _toast, value); }
    public bool Sound { get => _sound; set => Set(ref _sound, value); }
    [JsonIgnore] public override string Summary => $"Notify: {Message}";
}

public sealed class ClickStep : Step, IHasPosition
{
    [JsonIgnore] public override string Kind => "Click";
    private MouseBtn _button; private bool _useCurrent; private int _x, _y, _count = 1, _interval = 50;
    public MouseBtn Button { get => _button; set => Set(ref _button, value); }
    /// <summary>Click wherever the cursor already is instead of moving to X/Y.</summary>
    public bool UseCurrentPosition { get => _useCurrent; set => Set(ref _useCurrent, value); }
    public int X { get => _x; set => Set(ref _x, value); }
    public int Y { get => _y; set => Set(ref _y, value); }
    public int Count { get => _count; set => Set(ref _count, value); }
    public int IntervalMs { get => _interval; set => Set(ref _interval, value); }
    private ClickAction _action;
    public ClickAction Action { get => _action; set => Set(ref _action, value); }
    [JsonIgnore] public override string Summary =>
        $"{Button} {(Action == ClickAction.Click ? "click" : "button " + Action.ToString().ToLowerInvariant())}" +
        (UseCurrentPosition ? " at cursor" : $" at {X}, {Y}") +
        (Action == ClickAction.Click && Count > 1 ? $"  ×{Count} every {IntervalMs} ms" : "");
}

/// <summary>A recorded mouse movement, replayed point for point with its original timing.</summary>
public sealed class PathStep : Step
{
    [JsonIgnore] public override string Kind => "Path";
    private string _points = "";
    private (int T, int X, int Y)[] _parsed = Array.Empty<(int, int, int)>();

    /// <summary>"t,x,y;t,x,y;…" — milliseconds since the path started, and the screen position.</summary>
    public string Points
    {
        get => _points;
        set
        {
            _parsed = value.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split(','))
                .Select(p => (int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2])))
                .ToArray();
            Set(ref _points, value);
        }
    }

    public IReadOnlyList<(int T, int X, int Y)> Parsed() => _parsed;

    public static string Format(IEnumerable<(int T, int X, int Y)> points) =>
        string.Join(';', points.Select(p => $"{p.T},{p.X},{p.Y}"));

    [JsonIgnore] public override string Summary =>
        $"Mouse path: {_parsed.Length} points over {(_parsed.Length > 0 ? _parsed[^1].T : 0)} ms";
}

public sealed class MoveStep : Step, IHasPosition
{
    [JsonIgnore] public override string Kind => "Move";
    private int _x, _y;
    public int X { get => _x; set => Set(ref _x, value); }
    public int Y { get => _y; set => Set(ref _y, value); }
    [JsonIgnore] public override string Summary => $"Move mouse to {X}, {Y}";
}

public sealed class ScrollStep : Step
{
    [JsonIgnore] public override string Kind => "Scroll";
    private int _clicks = -3;
    /// <summary>Wheel notches; positive scrolls up, negative down.</summary>
    public int Clicks { get => _clicks; set => Set(ref _clicks, value); }
    [JsonIgnore] public override string Summary => $"Scroll {(Clicks < 0 ? "down" : "up")} {Math.Abs(Clicks)}";
}

public sealed class KeyStep : Step
{
    [JsonIgnore] public override string Kind => "Key";
    private string _keys = ""; private int _count = 1, _interval = 50;
    /// <summary>Key combination such as "Ctrl+Shift+A" or "Enter".</summary>
    public string Keys { get => _keys; set => Set(ref _keys, value); }
    public int Count { get => _count; set => Set(ref _count, value); }
    public int IntervalMs { get => _interval; set => Set(ref _interval, value); }
    [JsonIgnore] public override string Summary => $"Press {Keys}" + (Count > 1 ? $"  ×{Count} every {IntervalMs} ms" : "");
}

public sealed class TextStep : Step
{
    [JsonIgnore] public override string Kind => "Text";
    private string _text = "";
    public string Text { get => _text; set => Set(ref _text, value); }
    [JsonIgnore] public override string Summary => $"Type \"{Text}\"";
}

public sealed class WaitStep : Step
{
    [JsonIgnore] public override string Kind => "Wait";
    private int _ms = 500;
    public int Ms { get => _ms; set => Set(ref _ms, value); }
    [JsonIgnore] public override string Summary => $"Wait {Ms} ms";
}

public sealed class FindImageStep : ImageStep
{
    [JsonIgnore] public override string Kind => "Image";
    private int _timeout = 5000;
    private FoundAction _onFound; private bool _stop = true;
    public int TimeoutMs { get => _timeout; set => Set(ref _timeout, value); }
    public FoundAction OnFound { get => _onFound; set => Set(ref _onFound, value); }
    public bool StopIfNotFound { get => _stop; set => Set(ref _stop, value); }
    [JsonIgnore] public override string Summary =>
        $"Find image {ImageText} → {OnFound.ToString().ToLowerInvariant()}" +
        (StopIfNotFound ? "" : "  (continue if missing)");
}

public sealed class LaunchStep : Step
{
    [JsonIgnore] public override string Kind => "Open";
    private string _path = "", _args = "";
    public string Path { get => _path; set => Set(ref _path, value); }
    public string Arguments { get => _args; set => Set(ref _args, value); }
    [JsonIgnore] public override string Summary => $"Open {Path} {Arguments}".TrimEnd();
}

public sealed class CloseAppStep : Step
{
    [JsonIgnore] public override string Kind => "Close";
    private string _process = ""; private bool _force;
    /// <summary>Process name without .exe, e.g. "notepad".</summary>
    public string ProcessName { get => _process; set => Set(ref _process, value); }
    /// <summary>Kill the process if it does not close on request.</summary>
    public bool Force { get => _force; set => Set(ref _force, value); }
    [JsonIgnore] public override string Summary => $"Close {ProcessName}" + (Force ? " (force)" : "");
}

public sealed class Macro : Observable
{
    private string _name = "New macro", _hotkey = ""; private int _repeat = 1;
    public string Name { get => _name; set => Set(ref _name, value); }
    /// <summary>Global hotkey that toggles this macro, e.g. "Ctrl+Alt+1". Empty for none.</summary>
    public string Hotkey { get => _hotkey; set => Set(ref _hotkey, value); }
    /// <summary>How many times to run the step list; 0 repeats until stopped.</summary>
    public int Repeat { get => _repeat; set => Set(ref _repeat, value); }
    private int _mouseSpeed = 1500, _imperfection;
    /// <summary>Cursor travel speed in pixels per second for click, move and find-image steps; 0 jumps instantly.</summary>
    public int MouseSpeed { get => _mouseSpeed; set => Set(ref _mouseSpeed, value); }
    /// <summary>0-100: how much timing, aim and movement paths vary from run to run. 0 is exact.</summary>
    public int Imperfection { get => _imperfection; set => Set(ref _imperfection, value); }
    private HotkeyMode _hotkeyMode; private string _targetWindow = "", _triggerValue = ""; private TriggerKind _trigger;
    public HotkeyMode HotkeyMode { get => _hotkeyMode; set => Set(ref _hotkeyMode, value); }
    /// <summary>
    /// Part of a window title. When set, every position and region in the macro is relative to the
    /// top-left of that window's content area, so the macro keeps working after the window moves.
    /// </summary>
    public string TargetWindow { get => _targetWindow; set => Set(ref _targetWindow, value); }
    /// <summary>Starts the macro on its own; see <see cref="TriggerValue"/>.</summary>
    public TriggerKind Trigger { get => _trigger; set => Set(ref _trigger, value); }
    /// <summary>A time as HH:mm, part of a window title, or an image file name, depending on the trigger.</summary>
    public string TriggerValue { get => _triggerValue; set => Set(ref _triggerValue, value); }
    public ObservableCollection<Step> Steps { get; set; } = new();
}

public sealed class Settings
{
    public string StopHotkey { get; set; } = "Ctrl+Alt+X";
    public bool UseHid { get; set; }
    /// <summary>Hide the window in the notification area when minimised; hotkeys keep working.</summary>
    public bool MinimizeToTray { get; set; } = true;
    /// <summary>Show a small marker at the top of the screen while a macro runs or records.</summary>
    public bool ShowIndicator { get; set; } = true;
    public bool RecordMovement { get; set; } = true;
    /// <summary>Turn runs of recorded letter, digit and space presses into one "Type text" step.</summary>
    public bool MergeTyping { get; set; } = true;
}
