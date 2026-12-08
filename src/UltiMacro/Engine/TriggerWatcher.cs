using UltiMacro.Models;

namespace UltiMacro.Engine;

/// <summary>Decides which macros should start on their own. Poll it about once a second.</summary>
public sealed class TriggerWatcher
{
    // Last observed state per macro, tagged with the trigger settings it was observed under.
    private readonly Dictionary<Macro, (string Setup, bool Active)> _state = new();

    /// <summary>
    /// Returns the macros whose trigger has just become true. A window or image that is already
    /// there when first seen does not fire; it has to appear.
    /// </summary>
    public List<Macro> Poll(IEnumerable<Macro> macros, DateTime now, Func<string, bool> windowOpen, Func<string, bool> imageVisible)
    {
        var due = new List<Macro>();
        foreach (var macro in macros)
        {
            if (macro.Trigger == TriggerKind.None || string.IsNullOrWhiteSpace(macro.TriggerValue))
            {
                _state.Remove(macro);
                continue;
            }
            bool active = macro.Trigger switch
            {
                TriggerKind.DailyAt => TimeOnly.TryParse(macro.TriggerValue, out var time) && time.Hour == now.Hour && time.Minute == now.Minute,
                TriggerKind.WindowAppears => windowOpen(macro.TriggerValue),
                _ => imageVisible(macro.TriggerValue),
            };
            string setup = $"{macro.Trigger}|{macro.TriggerValue}";
            bool known = _state.TryGetValue(macro, out var last) && last.Setup == setup;
            bool before = known ? last.Active : macro.Trigger != TriggerKind.DailyAt && active;
            if (active && !before) due.Add(macro);
            _state[macro] = (setup, active);
        }
        return due;
    }
}
