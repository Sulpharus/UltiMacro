using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UltiMacro.Engine;
using UltiMacro.Input;
using UltiMacro.Models;
using UltiMacro.Vision;

namespace UltiMacro;

public partial class MainWindow : Window
{
    private const string FileFilter = "UltiMacro macro (*.ultimacro)|*.ultimacro";
    private const string DragFormat = "UltiMacro.Steps";

    private Macro? _recordTarget;
    private IndicatorWindow? _indicator;
    private TrayIcon? _tray;

    // Background work: triggers and the board light once a second, and the "hold to run" key watcher.
    private readonly TriggerWatcher _triggers = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private bool _polling, _trayHinted, _busyMinimize;
    private int _holdKey;

    // Step editing: undo snapshots of step lists, the copied steps, and the drag in progress.
    private readonly List<(Macro Macro, string Steps)> _undo = new();
    private string? _clipboard;
    private Point _dragStart;
    private Step? _dragStep;

    private Macro? Selected => MacroList.SelectedItem as Macro;
    private static Settings Settings => App.Store.Settings;

    public MainWindow()
    {
        InitializeComponent();
        foreach (var block in BlockCatalog.All)
        {
            var item = new MenuItem { Header = block.Name, ToolTip = block.Description, Tag = block };
            item.Click += AddBlock_Click;
            BlocksButton.ContextMenu!.Items.Add(item);
        }
        MacroList.ItemsSource = App.Store.Macros;
        foreach (var macro in App.Store.Macros) macro.PropertyChanged += Macro_PropertyChanged;

        App.Runner.StepStarted += (m, i) => Dispatcher.BeginInvoke(() => { if (m == Selected) StepList.SelectedIndex = i; });
        App.Runner.Finished += (m, message) => Dispatcher.BeginInvoke(() =>
        {
            _holdTimer.Stop();
            _indicator?.Hide();
            SetStatus($"{m.Name}: {message}");
        });
        _tick.Tick += (_, _) => Tick();
        _holdTimer.Tick += (_, _) =>
        {
            // The hotkey's key was released: end the "hold to run" macro.
            if ((Native.GetAsyncKeyState(_holdKey) & 0x8000) != 0) return;
            _holdTimer.Stop();
            App.Runner.Stop();
        };

        Loaded += (_, _) =>
        {
            App.Hotkeys.Attach(this);
            BackendBox.SelectedIndex = Settings.UseHid ? 1 : 0;
            RegisterHotkeys(); // after the input box, so the status line ends on the hotkey hint
            SettingsPanel.DataContext = Settings;
            StopHotkeyBox.Text = Settings.StopHotkey;
            if (App.Store.Macros.Count > 0) MacroList.SelectedIndex = 0;
            _tray = new TrayIcon(RestoreWindow, StopAll, Close);
            App.Runner.Notifier = (title, message, toast, sound) => Dispatcher.BeginInvoke(() => // called from the macro's worker thread
            {
                if (toast) _tray?.Notify(title, message);
                if (sound) System.Media.SystemSounds.Asterisk.Play();
            });
            _tick.Start();
        };
        Closed += (_, _) =>
        {
            _tick.Stop();
            _tray?.Dispose();
            _indicator?.Close();
        };
    }

    // ---- hotkeys -------------------------------------------------------------------------

    private void Macro_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Macro.Hotkey) && !HotkeyBox.IsKeyboardFocused) RegisterHotkeys();
    }

    // While a hotkey box has focus, global hotkeys are switched off so the keys reach the box
    // (otherwise pressing an already-registered combination would fire its macro instead).
    private void HotkeyBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        App.Hotkeys.Clear();
        SetStatus(sender == StopHotkeyBox
            ? "Press the key combination that stops macros. Esc cancels."
            : "Press the key combination for this macro. Backspace clears it, Esc cancels.");
    }

    private void HotkeyBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => RegisterHotkeys();

    /// <summary>Shared by the macro hotkey box and the stop hotkey box in the settings.</summary>
    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool forStop = sender == StopHotkeyBox;
        if (!forStop && Selected is null) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) return; // keep keyboard navigation working
        e.Handled = true;

        var mods = new List<int>();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods.Add(KeyMap.VkCtrl);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods.Add(KeyMap.VkAlt);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods.Add(KeyMap.VkShift);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods.Add(KeyMap.VkWin);

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (KeyMap.IsModifier(vk)) return; // wait for the actual key
        if (mods.Count == 0 && key == Key.Escape)
        {
            if (forStop) SettingsPopup.IsOpen = false;
            MacroList.Focus();
            return;
        }
        if (mods.Count == 0 && key is Key.Back or Key.Delete)
        {
            if (forStop) { SetStatus("The stop hotkey cannot be empty."); return; }
            Selected!.Hotkey = "";
            MacroList.Focus();
            return;
        }
        if (KeyMap.Name(vk) is null) { SetStatus("That key cannot be used in a hotkey."); return; }
        if (mods.Count == 0 && key is < Key.F1 or > Key.F24)
        {
            SetStatus("Add Ctrl, Alt, Shift or Win — a plain key as a hotkey would block normal typing.");
            return;
        }

        string combo = KeyMap.Format(mods, vk);
        if (forStop) StopHotkeyBox.Text = Settings.StopHotkey = combo;
        else Selected!.Hotkey = combo;
        MacroList.Focus(); // leaving the box re-registers all hotkeys
    }

    private void RegisterHotkeys()
    {
        App.Hotkeys.Clear();
        var failed = new List<string>();
        if (!App.Hotkeys.Register(Settings.StopHotkey, StopAll)) failed.Add(Settings.StopHotkey);
        foreach (var macro in App.Store.Macros)
        {
            if (string.IsNullOrWhiteSpace(macro.Hotkey)) continue;
            if (!App.Hotkeys.Register(macro.Hotkey, () => Toggle(macro))) failed.Add(macro.Hotkey);
        }
        SetStatus(failed.Count > 0
            ? "Could not register hotkey: " + string.Join(", ", failed) + " (invalid or used by another app)"
            : $"Ready. {Settings.StopHotkey} stops any macro or recording.");
    }

    // ---- title bar, tray and settings ----------------------------------------------------

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);
    private void Settings_Click(object sender, RoutedEventArgs e) => SettingsPopup.IsOpen = true;

    private void SettingsPopup_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) SettingsPopup.IsOpen = false;
    }

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
        if (WindowState != WindowState.Minimized || !Settings.MinimizeToTray) return;
        Hide(); // the tray icon brings it back
        // Windows 11 puts new tray icons under the ^ overflow arrow, so say where it went, once per session.
        // Not while a macro or picker is starting: a notification popping up would get in its way.
        if (_trayHinted || _busyMinimize) return;
        _trayHinted = true;
        _tray?.Notify("UltiMacro is still running",
            "Click the UltiMacro icon by the clock to open it. If you can't see it, it is under the ^ arrow; drag it onto the taskbar to keep it visible.");
    }

    /// <summary>Gets the window out of the way for a run, a recording or a screen pick.</summary>
    private void MinimizeForWork()
    {
        _busyMinimize = true;
        WindowState = WindowState.Minimized;
        _busyMinimize = false;
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ShowIndicator(string text, bool recording)
    {
        if (!Settings.ShowIndicator) return;
        _indicator ??= new IndicatorWindow();
        _indicator.Show(text, recording);
    }

    // ---- running -------------------------------------------------------------------------

    private void Toggle(Macro macro)
    {
        if (App.Recorder.IsRecording) return;
        if (macro.HotkeyMode == HotkeyMode.Hold)
        {
            // Runs until the hotkey's last key (the non-modifier) is let go; _holdTimer watches for that.
            if (App.Runner.IsRunning || !KeyMap.TryParse(macro.Hotkey, out int[] vks)) return;
            _holdKey = vks[^1];
            Run(macro, forever: true);
            if (App.Runner.IsRunning) _holdTimer.Start();
        }
        else if (App.Runner.IsRunning) App.Runner.Stop();
        else Run(macro);
    }

    private void Run(Macro macro, bool forever = false)
    {
        if (ResolveBackend() is not { } input) return;
        SetStatus($"{macro.Name}: running on {input.Name}. {Settings.StopHotkey} stops it.");
        ShowIndicator($"Running {macro.Name}  ·  {Settings.StopHotkey} stops", recording: false);
        App.Runner.Start(macro, input, App.Store.ImageDir, FindMacro, forever);
    }

    private static Macro? FindMacro(string name) =>
        App.Store.Macros.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Never falls back silently: if hardware input was chosen and the board is missing, do not run.</summary>
    private IInputBackend? ResolveBackend()
    {
        if (!Settings.UseHid) return App.Software;
        if (App.Hid.IsConnected || App.Hid.Connect()) return App.Hid;
        SetStatus("Hardware HID board not found. Plug it in, or switch Input to Software.");
        return null;
    }

    private void StopAll()
    {
        App.Runner.Stop();
        if (App.Recorder.IsRecording) FinishRecording();
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } macro || App.Runner.IsRunning || App.Recorder.IsRecording) return;
        App.Store.Save();
        MinimizeForWork(); // get out of the way so input reaches the target app
        await Task.Delay(400);
        Run(macro);
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopAll();

    /// <summary>Once a second: refresh the board light and start any macro whose trigger just came true.</summary>
    private void Tick()
    {
        UpdateBoardLight();
        if (_polling || App.Runner.IsRunning || App.Recorder.IsRecording) return;
        var macros = App.Store.Macros.Where(m => m.Trigger != TriggerKind.None).ToList();
        if (macros.Count == 0) return;

        _polling = true;
        string imageDir = App.Store.ImageDir;
        DateTime now = DateTime.Now;
        Task.Run(() => // screen capture and matching are too slow for the UI thread
        {
            PixelBuffer? screen = null;
            bool ImageVisible(string name)
            {
                string path = Path.IsPathRooted(name) ? name : Path.Combine(imageDir, name);
                if (!File.Exists(path)) return false;
                screen ??= ScreenCapture.CaptureVirtualScreen();
                return ImageMatcher.Find(screen, PixelBuffer.Load(path), 20) != null;
            }
            try { return _triggers.Poll(macros, now, title => WindowFinder.Find(title) != null, ImageVisible); }
            catch (Exception) { return new List<Macro>(); } // e.g. an unreadable image; try again next second
        }).ContinueWith(task =>
        {
            _polling = false;
            if (task.Result.FirstOrDefault() is { } due && !App.Runner.IsRunning && !App.Recorder.IsRecording) Run(due);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ---- recording -----------------------------------------------------------------------

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (App.Recorder.IsRecording) { FinishRecording(); return; }
        if (Selected is not { } macro || App.Runner.IsRunning) return;
        if (EditOrigin() is not { } origin) return;
        _recordTarget = macro;
        RecordButton.Content = "■ Finish recording";
        SetStatus($"Recording into {macro.Name}. Press {Settings.StopHotkey} to finish.");
        MinimizeForWork();
        ShowIndicator($"Recording  ·  {Settings.StopHotkey} finishes", recording: true);
        App.Recorder.Start(Settings.StopHotkey, Settings.RecordMovement, Settings.MergeTyping, origin);
    }

    private void FinishRecording()
    {
        var steps = App.Recorder.Stop();
        _indicator?.Hide();
        if (_recordTarget is { } macro && steps.Count > 0)
        {
            Snapshot(macro);
            foreach (var step in steps) macro.Steps.Add(step);
        }
        RecordButton.Content = "● Record";
        SetStatus($"Recorded {steps.Count} steps.");
        RestoreWindow();
        Reindent();
    }

    // ---- macros --------------------------------------------------------------------------

    private void MacroList_SelectionChanged(object sender, SelectionChangedEventArgs e) => Reindent();

    private void NewMacro_Click(object sender, RoutedEventArgs e)
    {
        var macro = new Macro();
        macro.PropertyChanged += Macro_PropertyChanged;
        App.Store.Macros.Add(macro);
        MacroList.SelectedItem = macro;
    }

    private void DeleteMacro_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } macro) return;
        if (MessageBox.Show(this, $"Delete \"{macro.Name}\"?", "UltiMacro", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        macro.PropertyChanged -= Macro_PropertyChanged;
        App.Store.Macros.Remove(macro);
        RegisterHotkeys();
    }

    private void ExportMacro_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } macro) return;
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = FileFilter, FileName = macro.Name };
        if (dialog.ShowDialog(this) != true) return;
        App.Store.Export(macro, dialog.FileName);
        SetStatus($"Exported {macro.Name} to {dialog.FileName}.");
    }

    private void ImportMacro_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = FileFilter };
        if (dialog.ShowDialog(this) != true) return;
        Macro macro;
        try { macro = App.Store.Import(dialog.FileName); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            SetStatus("Could not import: " + ex.Message);
            return;
        }
        macro.PropertyChanged += Macro_PropertyChanged;
        MacroList.SelectedItem = macro;
        RegisterHotkeys(); // reports a clash if the imported hotkey is already taken
    }

    // ---- step list -----------------------------------------------------------------------

    /// <summary>Opens the button's step menu (shared by "Add step" and "Logic").</summary>
    private void AddStepButton_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var menu = button.ContextMenu!;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void AddStep_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } macro) return;
        Step step = ((MenuItem)sender).Tag switch
        {
            "click" => new ClickStep(),
            "move" => new MoveStep(),
            "scroll" => new ScrollStep(),
            "key" => new KeyStep(),
            "text" => new TextStep(),
            "wait" => new WaitStep(),
            "findImage" => new FindImageStep(),
            "launch" => new LaunchStep(),
            "closeApp" => new CloseAppStep(),
            "focusWindow" => new FocusWindowStep(),
            "if" => new IfStep(),
            "else" => new ElseStep(),
            "loop" => new LoopStep(),
            "break" => new BreakStep(),
            "end" => new EndStep(),
            "waitUntil" => new WaitUntilStep(),
            "runMacro" => new RunMacroStep(),
            _ => new StopStep(),
        };
        Snapshot(macro);
        int index = SelectedSteps() is [.., var last] ? macro.Steps.IndexOf(last) + 1 : macro.Steps.Count;
        macro.Steps.Insert(index, step);
        if (step is IfStep or LoopStep) macro.Steps.Insert(index + 1, new EndStep()); // a block is no use without its End
        Select(new[] { step });
    }

    /// <summary>Drops a block from the catalog into the step list after the selected step.</summary>
    private void AddBlock_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } macro || ((MenuItem)sender).Tag is not BlockInfo block) return;
        var steps = block.Create();
        Snapshot(macro);
        int index = SelectedSteps() is [.., var last] ? macro.Steps.IndexOf(last) + 1 : macro.Steps.Count;
        foreach (var step in steps) macro.Steps.Insert(index++, step);
        Select(steps);
    }

    private void RemoveStep_Click(object sender, RoutedEventArgs e)
    {
        var steps = SelectedSteps();
        if (Selected is not { } macro || steps.Count == 0) return;
        Snapshot(macro);
        int index = macro.Steps.IndexOf(steps[0]);
        foreach (var step in steps) macro.Steps.Remove(step);
        Reindent();
        StepList.SelectedIndex = Math.Min(index, macro.Steps.Count - 1);
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveSteps(-1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveSteps(1);

    private void MoveSteps(int delta)
    {
        var steps = SelectedSteps();
        if (Selected is not { } macro || steps.Count == 0) return;
        if (delta > 0) steps.Reverse(); // move the leading edge first so the selection keeps its order
        int edge = macro.Steps.IndexOf(steps[0]) + delta;
        if (edge < 0 || edge >= macro.Steps.Count) return;
        Snapshot(macro);
        foreach (var step in steps)
        {
            int i = macro.Steps.IndexOf(step);
            macro.Steps.Move(i, i + delta);
        }
        Select(steps);
    }

    private void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        Copy_Click(sender, e);
        Paste_Click(sender, e);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var steps = SelectedSteps();
        if (steps.Count > 0) _clipboard = JsonSerializer.Serialize(steps, Store.Json);
    }

    private void Paste_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } macro || _clipboard is null) return;
        var copies = JsonSerializer.Deserialize<List<Step>>(_clipboard, Store.Json)!;
        Snapshot(macro);
        int index = SelectedSteps() is [.., var last] ? macro.Steps.IndexOf(last) + 1 : macro.Steps.Count;
        foreach (var step in copies) macro.Steps.Insert(index++, step);
        Select(copies);
    }

    private void ToggleEnabled_Click(object sender, RoutedEventArgs e)
    {
        var steps = SelectedSteps();
        if (Selected is not { } macro || steps.Count == 0) return;
        Snapshot(macro);
        bool enable = !steps.All(s => s.Enabled);
        foreach (var step in steps) step.Enabled = enable;
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        int i = _undo.FindLastIndex(u => u.Macro == Selected);
        if (i < 0) { SetStatus("Nothing to undo."); return; }
        var (macro, json) = _undo[i];
        _undo.RemoveAt(i);
        macro.Steps.Clear();
        foreach (var step in JsonSerializer.Deserialize<List<Step>>(json, Store.Json)!) macro.Steps.Add(step);
        Reindent();
        SetStatus("Undid the last change to the step list.");
    }

    private void StepList_KeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        Action<object, RoutedEventArgs>? action = e.Key switch
        {
            Key.Delete => RemoveStep_Click,
            Key.D when ctrl => Duplicate_Click,
            Key.C when ctrl => Copy_Click,
            Key.V when ctrl => Paste_Click,
            Key.E when ctrl => ToggleEnabled_Click,
            Key.Z when ctrl => Undo_Click,
            _ => null,
        };
        if (action is null) return;
        action(sender, e);
        e.Handled = true;
    }

    // Drag a step (or the whole selection, when dragging one of its steps) to reorder.

    private void StepList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(StepList);
        _dragStep = StepAt(e.OriginalSource)?.DataContext as Step;
    }

    private void StepList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStep is not { } step || e.LeftButton != MouseButtonState.Pressed) return;
        Vector moved = e.GetPosition(StepList) - _dragStart;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStep = null;
        var steps = StepList.SelectedItems.Contains(step) ? SelectedSteps() : new List<Step> { step };
        DragDrop.DoDragDrop(StepList, new DataObject(DragFormat, steps), DragDropEffects.Move);
    }

    private void StepList_Drop(object sender, DragEventArgs e)
    {
        if (Selected is not { } macro || e.Data.GetData(DragFormat) is not List<Step> steps) return;
        var over = StepAt(e.OriginalSource);
        var target = over?.DataContext as Step;
        if (target != null && steps.Contains(target)) return;
        bool below = over != null && e.GetPosition(over).Y > over.ActualHeight / 2; // lower half: drop after it

        Snapshot(macro);
        foreach (var step in steps) macro.Steps.Remove(step);
        int index = target is null ? macro.Steps.Count : macro.Steps.IndexOf(target) + (below ? 1 : 0);
        foreach (var step in steps) macro.Steps.Insert(index++, step);
        Select(steps);
    }

    private ListBoxItem? StepAt(object source) =>
        source is DependencyObject element ? ItemsControl.ContainerFromElement(StepList, element) as ListBoxItem : null;

    /// <summary>The selected steps in list order.</summary>
    private List<Step> SelectedSteps() => Selected is { } macro
        ? StepList.SelectedItems.Cast<Step>().OrderBy(macro.Steps.IndexOf).ToList()
        : new List<Step>();

    private void Select(IEnumerable<Step> steps)
    {
        Reindent();
        StepList.SelectedItems.Clear();
        foreach (var step in steps) StepList.SelectedItems.Add(step);
        StepList.Focus();
    }

    /// <summary>Remembers the macro's step list so the next structural change can be undone.</summary>
    private void Snapshot(Macro macro)
    {
        _undo.Add((macro, JsonSerializer.Serialize(macro.Steps.ToList(), Store.Json)));
        if (_undo.Count > 50) _undo.RemoveAt(0);
    }

    /// <summary>Indents the steps inside If and Loop blocks.</summary>
    private void Reindent()
    {
        if (Selected is not { } macro) return;
        int[] depths = Blocks.Depths(macro.Steps);
        for (int i = 0; i < depths.Length; i++) macro.Steps[i].Indent = depths[i] * 18;
    }

    // ---- step editors --------------------------------------------------------------------

    /// <summary>
    /// What positions in the selected macro are measured from: the screen, or its target window.
    /// Null (with a status message) when a target window is set but cannot be found.
    /// </summary>
    private (int X, int Y)? EditOrigin()
    {
        if (Selected is not { TargetWindow.Length: > 0 } macro) return (0, 0);
        if (WindowFinder.Find(macro.TargetWindow) is { } window) return (window.X, window.Y);
        SetStatus($"Target window \"{macro.TargetWindow}\" is not open. Open it, or clear Target window.");
        return null;
    }

    private async Task<Native.POINT> CursorAfterCountdown()
    {
        for (int s = 3; s > 0; s--)
        {
            SetStatus($"Move the mouse to the target… capturing in {s}");
            await Task.Delay(1000);
        }
        Native.GetCursorPos(out var p);
        return p;
    }

    private async void PickPosition_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not IHasPosition target) return;
        var p = await CursorAfterCountdown();
        if (EditOrigin() is not { } origin) return;
        target.X = p.X - origin.X;
        target.Y = p.Y - origin.Y;
        SetStatus($"Position set to {target.X}, {target.Y}.");
    }

    private async void PickPixel_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ConditionStep step) return;
        var p = await CursorAfterCountdown();
        if (EditOrigin() is not { } origin) return;
        var screen = ScreenCapture.CaptureVirtualScreen(); // the cursor itself is not part of a capture
        int i = ((p.Y - screen.OriginY) * screen.Width + p.X - screen.OriginX) * 4;
        step.X = p.X - origin.X;
        step.Y = p.Y - origin.Y;
        step.Color = $"#{screen.Data[i + 2]:X2}{screen.Data[i + 1]:X2}{screen.Data[i]:X2}"; // stored as BGRX
        SetStatus($"Pixel {step.X}, {step.Y} is {step.Color}.");
    }

    /// <summary>Hides the window, freezes the screen and lets the user drag out a rectangle on it.</summary>
    private async Task<(PixelBuffer Shot, Int32Rect Area)?> PickScreenArea()
    {
        MinimizeForWork();
        await Task.Delay(350); // let the minimise animation finish before the screenshot
        var shot = ScreenCapture.CaptureVirtualScreen();
        var picker = new RegionCaptureWindow(shot);
        bool ok = picker.ShowDialog() == true;
        RestoreWindow();
        return ok && picker.Selection is { } area ? (shot, area) : null;
    }

    private async void CaptureImage_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ImageStep step) return;
        if (await PickScreenArea() is not var (shot, r)) return;
        string name = $"img_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        shot.Crop(r.X, r.Y, r.Width, r.Height).SavePng(Path.Combine(App.Store.ImageDir, name));
        step.ImagePath = name;
    }

    /// <summary>Auto ad skip can watch for several ads: each capture is added to the list instead of replacing it.</summary>
    private async void AddAdImage_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not AdSkipStep step) return;
        if (await PickScreenArea() is not var (shot, r)) return;
        string name = $"ad_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        shot.Crop(r.X, r.Y, r.Width, r.Height).SavePng(Path.Combine(App.Store.ImageDir, name));
        step.ImagePath = step.ImagePath.Length == 0 ? name : step.ImagePath + ";" + name;
    }

    private void ClearAdImages_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is AdSkipStep step) step.ImagePath = "";
    }

    private async void PickRegion_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ImageStep step) return;
        if (EditOrigin() is not { } origin) return;
        if (await PickScreenArea() is not var (shot, r)) return;
        step.RegionX = shot.OriginX + r.X - origin.X;
        step.RegionY = shot.OriginY + r.Y - origin.Y;
        step.RegionW = r.Width;
        step.RegionH = r.Height;
    }

    private void ClearRegion_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ImageStep step) return;
        step.RegionX = step.RegionY = step.RegionW = step.RegionH = 0;
    }

    // ---- status bar ----------------------------------------------------------------------

    private void BackendBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        Settings.UseHid = BackendBox.SelectedIndex == 1;
        if (!Settings.UseHid) SetStatus("Input: software injection.");
        else
            SetStatus(App.Hid.IsConnected || App.Hid.Connect()
                ? $"Hardware HID board connected on {App.Hid.PortName}."
                : "Hardware HID board not found. Flash firmware/pico onto a Raspberry Pi Pico and plug it in.");
        UpdateBoardLight();
    }

    private void UpdateBoardLight()
    {
        BoardPanel.Visibility = Settings.UseHid ? Visibility.Visible : Visibility.Collapsed;
        bool connected = App.Hid.IsConnected;
        BoardDot.Fill = (Brush)FindResource(connected ? "Success" : "Danger");
        BoardText.Text = connected ? $"Board on {App.Hid.PortName}" : "No board";
    }

    private async void TestBoard_Click(object sender, RoutedEventArgs e)
    {
        if (App.Runner.IsRunning || App.Recorder.IsRecording) return;
        SetStatus("Looking for the board…");
        try
        {
            // Serial probing and the closed-loop mouse move block, so keep them off the UI thread.
            bool? moved = await Task.Run<bool?>(() =>
            {
                if (!App.Hid.IsConnected && !App.Hid.Connect()) return null;
                Native.GetCursorPos(out var start);
                App.Hid.MoveTo(start.X + 40, start.Y);
                Native.GetCursorPos(out var there);
                App.Hid.MoveTo(start.X, start.Y);
                App.Hid.ReleaseAll();
                return there.X != start.X;
            });
            SetStatus(moved switch
            {
                null => "Hardware HID board not found on any serial port.",
                true => $"Board on {App.Hid.PortName} answered and moved the mouse.",
                false => $"Board on {App.Hid.PortName} answered, but the mouse did not move. Check that it shows up as a USB mouse.",
            });
        }
        catch (InvalidOperationException ex) { SetStatus(ex.Message); }
        UpdateBoardLight();
    }

    private void SetStatus(string text) => StatusText.Text = text;
}
