using UltiMacro.Models;

namespace UltiMacro.Engine;

/// <summary>A ready-made, parameterised piece of macro that can be dropped into the step list.</summary>
/// <param name="Create">Makes fresh steps each time. A block can be one smart step or a short sequence of ordinary ones.</param>
public sealed record BlockInfo(string Name, string Description, Func<Step[]> Create);

/// <summary>The blocks offered by the "+ Blocks" menu.</summary>
public static class BlockCatalog
{
    public static IReadOnlyList<BlockInfo> All { get; } = new BlockInfo[]
    {
        new("Auto ad skip: start watching",
            "Closes popup ads while the macro runs, at the first chance or after the time you set. Capture the ad's close button once and it is found again on every run.",
            () => new Step[] { new AdSkipStep() }),
        new("Auto ad skip: stop watching",
            "Ends the watching started by an earlier Auto ad skip step. Without it, watching lasts until the macro ends.",
            () => new Step[] { new AdSkipStep { Stop = true } }),
        new("Retry until success",
            "A loop that repeats a section until a condition holds, with a try limit. Put your steps between the Loop and the If, and set what counts as success in the If.",
            () => new Step[]
            {
                new LoopStep { Mode = LoopMode.Count, Count = 5 },
                new IfStep { Condition = ConditionKind.ImageVisible },
                new BreakStep(),
                new EndStep(),
                new WaitStep { Ms = 1000 },
                new EndStep(),
            }),
        new("Wait for page ready",
            "Waits until the screen (or a region) has stopped changing, instead of guessing a fixed wait.",
            () => new Step[] { new StableStep() }),
        new("Dismiss cookie banners: start watching",
            "Like Auto ad skip, set up for consent banners. Capture the Reject or Close button once; it is clicked whenever a banner shows up. Stop it with Auto ad skip: stop watching.",
            () => new Step[] { new AdSkipStep { Title = "Dismiss banners", MaxTries = 2, PollMs = 1500 } }),
        new("Auto-close popup windows: start watching",
            "Closes windows by title (update, rating or \"are you sure\" dialogs) as soon as they open, or after a delay.",
            () => new Step[] { new PopupStep() }),
        new("Auto-close popup windows: stop",
            "Ends the popup closing started earlier.",
            () => new Step[] { new PopupStep { Stop = true } }),
        new("Keep session alive: start",
            "Nudges the mouse or presses a harmless key now and then so idle timeouts and screen savers don't kick in.",
            () => new Step[] { new KeepAliveStep() }),
        new("Keep session alive: stop",
            "Ends the keep-alive started earlier.",
            () => new Step[] { new KeepAliveStep { Stop = true } }),
        new("Click every match",
            "Clicks every place an image shows up, top to bottom, looking again after each click. Good for lists like \"every unread mail\".",
            () => new Step[] { new ClickAllStep() }),
        new("Error recovery",
            "When an error screen or window shows up, closes the app, starts it again and runs the macro from the top, up to a restart limit.",
            () => new Step[] { new RecoverStep { Condition = ConditionKind.ImageVisible } }),
        new("Stuck watchdog: start",
            "Ends the run with an error if the screen stops changing for too long, so a hung macro doesn't run unattended.",
            () => new Step[] { new WatchdogStep() }),
        new("Stuck watchdog: stop",
            "Ends the watchdog started earlier, e.g. before a deliberately long wait.",
            () => new Step[] { new WatchdogStep { Stop = true } }),
        new("Notify when done",
            "Shows a tray notification and plays a sound. Put it at the end of a long macro, or inside a handler macro to hear about errors.",
            () => new Step[] { new NotifyStep() }),
        new("When something happens: run a macro",
            "An event handler. Watches for an image or window to appear (or a pixel to change) and runs a macro of yours as a sub-loop, then carries on. Use it for popups, error screens, anything unpredictable.",
            () => new Step[] { new WatchStep { Condition = ConditionKind.ImageVisible } }),
        new("When: stop all handlers",
            "Removes every When handler armed earlier in this run.",
            () => new Step[] { new WatchStep { Stop = true } }),
    };
}
