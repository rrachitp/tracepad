using Tracepad.Core.Model;

namespace Tracepad.Core.Analysis;

public sealed class ProcessNode(ProcessStats stats)
{
    public ProcessStats Stats { get; } = stats;

    public List<ProcessNode> Children { get; } = [];

    public double TotalCpu { get; internal set; }

    public long TotalWorkingSet { get; internal set; }

    public int Descendants { get; internal set; }
}

public sealed record TreeRow(ProcessNode Node, int Depth, bool HasChildren, bool Expanded);

public static class ProcessTree
{
    public static IReadOnlyList<ProcessNode> Build(IReadOnlyList<ProcessStats> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);
        var nodes = new Dictionary<int, ProcessNode>(processes.Count);
        foreach (var p in processes)
        {
            nodes.TryAdd(p.Pid, new ProcessNode(p));
        }

        var roots = new List<ProcessNode>();
        foreach (var node in nodes.Values)
        {
            var parentPid = node.Stats.ParentPid;
            if (parentPid != node.Stats.Pid
                && nodes.TryGetValue(parentPid, out var parent)
                && IsPlausibleParent(parent.Stats, node.Stats)
                && !CreatesCycle(nodes, node.Stats.Pid, parentPid))
            {
                parent.Children.Add(node);
            }
            else
            {
                roots.Add(node);
            }
        }

        foreach (var root in roots)
        {
            Aggregate(root, 0);
        }

        return roots;
    }

    private static bool IsPlausibleParent(ProcessStats parent, ProcessStats child) =>
        parent.StartTime is null || child.StartTime is null || parent.StartTime <= child.StartTime;

    private static bool CreatesCycle(Dictionary<int, ProcessNode> nodes, int childPid, int parentPid)
    {
        var seen = new HashSet<int> { childPid };
        var current = parentPid;
        for (var guard = 0; guard < 4096; guard++)
        {
            if (!seen.Add(current))
            {
                return true;
            }

            if (!nodes.TryGetValue(current, out var node) || node.Stats.ParentPid == current)
            {
                return false;
            }

            current = node.Stats.ParentPid;
        }

        return true;
    }

    private static void Aggregate(ProcessNode node, int depth)
    {
        double cpu = node.Stats.CpuPercent;
        long ws = node.Stats.WorkingSet;
        var count = 0;
        if (depth < 512)
        {
            foreach (var child in node.Children)
            {
                Aggregate(child, depth + 1);
                cpu += child.TotalCpu;
                ws += child.TotalWorkingSet;
                count += 1 + child.Descendants;
            }
        }

        node.TotalCpu = Math.Min(100, cpu);
        node.TotalWorkingSet = ws;
        node.Descendants = count;
    }

    public static IReadOnlyList<TreeRow> Flatten(IEnumerable<ProcessNode> roots, Func<ProcessNode, bool> isExpanded,
        Comparison<ProcessNode> order)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(isExpanded);
        var rows = new List<TreeRow>();
        var stack = new Stack<(ProcessNode Node, int Depth)>();
        var sortedRoots = roots.ToList();
        sortedRoots.Sort(order);
        for (var i = sortedRoots.Count - 1; i >= 0; i--)
        {
            stack.Push((sortedRoots[i], 0));
        }

        while (stack.Count > 0)
        {
            var (node, depth) = stack.Pop();
            var expanded = node.Children.Count > 0 && isExpanded(node);
            rows.Add(new TreeRow(node, depth, node.Children.Count > 0, expanded));
            if (!expanded)
            {
                continue;
            }

            var kids = node.Children.ToList();
            kids.Sort(order);
            for (var i = kids.Count - 1; i >= 0; i--)
            {
                stack.Push((kids[i], depth + 1));
            }
        }

        return rows;
    }
}
