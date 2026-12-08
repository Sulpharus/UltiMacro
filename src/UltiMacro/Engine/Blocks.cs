using UltiMacro.Models;

namespace UltiMacro.Engine;

/// <summary>Pairs If / Else / Loop steps with their End in a flat step list.</summary>
public static class Blocks
{
    /// <summary>Jump targets per step index; -1 where not applicable.</summary>
    /// <param name="Open">For Else and End: the If or Loop it belongs to.</param>
    /// <param name="Else">For If: its Else, if any.</param>
    /// <param name="Close">For If, Else and Loop: the matching End.</param>
    /// <param name="Parent">For every step: the If or Loop it sits inside.</param>
    public sealed record Map(int[] Open, int[] Else, int[] Close, int[] Parent);

    /// <summary>Throws <see cref="FormatException"/> when blocks are not properly closed.</summary>
    public static Map Match(IReadOnlyList<Step> steps)
    {
        int n = steps.Count;
        int[] open = Filled(n), els = Filled(n), close = Filled(n), parent = Filled(n);
        var stack = new Stack<int>();
        for (int i = 0; i < n; i++)
        {
            switch (steps[i])
            {
                case IfStep or LoopStep:
                    parent[i] = stack.Count > 0 ? stack.Peek() : -1;
                    stack.Push(i);
                    break;
                case ElseStep:
                    if (stack.Count == 0 || steps[stack.Peek()] is not IfStep || els[stack.Peek()] >= 0)
                        throw new FormatException($"Step {i + 1}: Else without a matching If.");
                    open[i] = stack.Peek();
                    els[open[i]] = i;
                    parent[i] = parent[open[i]];
                    break;
                case EndStep:
                    if (stack.Count == 0) throw new FormatException($"Step {i + 1}: End without a matching If or Loop.");
                    open[i] = stack.Pop();
                    close[open[i]] = i;
                    if (els[open[i]] >= 0) close[els[open[i]]] = i;
                    parent[i] = parent[open[i]];
                    break;
                default:
                    parent[i] = stack.Count > 0 ? stack.Peek() : -1;
                    break;
            }
        }
        if (stack.Count > 0) throw new FormatException($"Step {stack.Peek() + 1}: \"{steps[stack.Peek()].Summary}\" has no End.");
        return new Map(open, els, close, parent);
    }

    /// <summary>Nesting level of each step, for indenting the list. Tolerates unbalanced blocks.</summary>
    public static int[] Depths(IReadOnlyList<Step> steps)
    {
        var depths = new int[steps.Count];
        int depth = 0;
        for (int i = 0; i < steps.Count; i++)
        {
            if (steps[i] is EndStep or ElseStep) depth = Math.Max(0, depth - 1);
            depths[i] = depth;
            if (steps[i] is IfStep or LoopStep or ElseStep) depth++;
        }
        return depths;
    }

    private static int[] Filled(int n)
    {
        var a = new int[n];
        Array.Fill(a, -1);
        return a;
    }
}
