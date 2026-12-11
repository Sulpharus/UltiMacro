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
        new("When something happens: run a macro",
            "An event handler. Watches for an image or window to appear (or a pixel to change) and runs a macro of yours as a sub-loop, then carries on. Use it for popups, error screens, anything unpredictable.",
            () => new Step[] { new WatchStep { Condition = ConditionKind.ImageVisible } }),
        new("When: stop all handlers",
            "Removes every When handler armed earlier in this run.",
            () => new Step[] { new WatchStep { Stop = true } }),
    };
}
