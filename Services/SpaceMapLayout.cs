using System.Windows;

namespace AmpUp.Services;

/// <summary>
/// Where the Spaces go on the map: Home on the left, the Spaces it opens in the next column, the ones those open after
/// that. Every Space gets one wire, from the first control that leads to it, running in its own lane between the
/// columns, so wires don't pass behind cards.
/// </summary>
public sealed class SpaceMapLayout
{
    /// <summary>Something that opens a Space. The first way in, starting at Home, gets the wire.</summary>
    /// <param name="From">Space it is in, "" = Home.</param>
    /// <param name="Y">Its height on that card, from the top.</param>
    public readonly record struct Link(string From, string To, double Y);

    public sealed record Wire(Link Link, IReadOnlyList<Point> Points);

    public const double Entry = 20;                              // a wire arrives this far below the top of a card
    private const double RowGap = 34, Lane = 13, Margin = 26;    // Margin: from a card to the first lane
    private const double FullColumn = 1150;                      // a higher column is split in two

    public Dictionary<string, Point> At { get; } = new() { [""] = default };
    public List<Wire> Wires { get; } = new();
    /// <summary>Spaces you can get to from Home.</summary>
    public HashSet<string> Reached { get; } = new() { "" };
    public double Width { get; private set; }
    public double Height { get; private set; }

    /// <param name="spaces">All Spaces but Home, with the size of their cards.</param>
    /// <param name="home">Size of Home and what is below it.</param>
    public SpaceMapLayout(IReadOnlyList<(string Name, Size Size)> spaces, Size home, IReadOnlyList<Link> links)
    {
        var heights = spaces.ToDictionary(s => s.Name, s => s.Size.Height);
        var widths = spaces.ToDictionary(s => s.Name, s => s.Size.Width);
        (widths[""], heights[""]) = (home.Width, home.Height);

        // Column by column, in the order of the keys that open them
        var tree = new List<Link>();
        var columns = new List<List<string>> { new() { "" } };
        for (var from = new List<string> { "" }; from.Count > 0;)
        {
            var next = new List<string>();
            foreach (var space in from)
                foreach (var link in links.Where(l => l.From == space).OrderBy(l => l.Y))
                    if (heights.ContainsKey(link.To) && Reached.Add(link.To)) { tree.Add(link); next.Add(link.To); }
            columns.AddRange(Split(next, heights));
            from = next;
        }
        double HeightOf(List<string> column) => column.Sum(s => heights[s]) + (column.Count - 1) * RowGap;

        // Spaces nothing opens fill up the emptiest column
        var loose = new HashSet<string>();
        foreach (var (name, _) in spaces.Where(s => !Reached.Contains(s.Name)))
        {
            var column = columns.MinBy(HeightOf)!;
            if (HeightOf(column) + heights[name] > Math.Max(FullColumn, columns.Max(HeightOf))) columns.Add(column = new());
            column.Add(name);
            loose.Add(name);
        }
        Height = columns.Max(HeightOf);

        var columnOf = new Dictionary<string, int>();
        for (int c = 0; c < columns.Count; c++)
        {
            // Beside the Spaces that lead here, as far as there is room
            double y = 0, free = Height - HeightOf(columns[c]);
            var parents = tree.Where(l => columns[c].Contains(l.To)).Select(l => l.From).Distinct().ToList();
            if (parents.Count > 0) y = Math.Clamp(parents.Average(p => At[p].Y + heights[p] / 2) - HeightOf(columns[c]) / 2, 0, free);
            foreach (var space in columns[c])
            {
                At[space] = new Point(0, y);
                columnOf[space] = c;
                y += heights[space] + RowGap;
            }
        }

        // The heights at which each wire passes the space between two columns
        var passes = Enumerable.Range(0, columns.Count).Select(_ => new List<(int Wire, double In, double Out)>()).ToArray();
        var through = new Dictionary<(int Column, int Gap), int>();
        var starts = new Dictionary<(string, double), int>();
        // Wires to the next column first: they have no choice. Longer ones then take the way that crosses the fewest.
        foreach (int w in Enumerable.Range(0, tree.Count).OrderBy(w => columnOf[tree[w].To] - columnOf[tree[w].From]))
        {
            var link = tree[w];
            int twin = starts[(link.From, link.Y)] = starts.GetValueOrDefault((link.From, link.Y), -1) + 1; // one key, two Spaces
            int first = columnOf[link.From], last = columnOf[link.To];
            double start = At[link.From].Y + link.Y + twin * 6, end = At[link.To].Y + Entry;
            var (best, least) = (new List<int>(), double.MaxValue);
            void Try(int c, double y, List<int> gaps, double cost)
            {
                if (cost >= least) return;
                double Pass(double to) => cost + Math.Abs(to - y) / 1e5 + passes[c].Sum(p => Math.Min(Cost(p, (w, y, to)), Cost((w, y, to), p)));
                if (c + 1 == last)
                {
                    double all = Pass(end);
                    if (all < least) (best, least) = (gaps, all);
                    return;
                }
                for (int gap = 0; gap <= columns[c + 1].Count; gap++)
                    Try(c + 1, GapAt(c + 1, gap), new List<int>(gaps) { gap }, Pass(GapAt(c + 1, gap)));
            }
            Try(first, start, new(), 0);

            double at = start;
            for (int c = first; c < last; c++)
            {
                double next = end;
                if (c + 1 < last)
                {
                    int gap = best[c - first];
                    next = GapAt(c + 1, gap);
                    through[(c + 1, gap)] = through.GetValueOrDefault((c + 1, gap)) + 1;
                }
                passes[c].Add((w, at, next));
                at = next;
            }
        }

        // Between two cards, or above or below them all; the next free place there
        double GapAt(int column, int gap)
        {
            var cards = columns[column];
            double y = gap < cards.Count ? At[cards[gap]].Y - RowGap / 2 : At[cards[^1]].Y + heights[cards[^1]] + RowGap / 2;
            int n = through.GetValueOrDefault((column, gap));
            return y + (n % 2 == 0 ? 1 : -1) * ((n + 1) / 2) * 5;
        }

        var points = tree.Select(_ => new List<Point>()).ToArray();
        double x = 0;
        for (int c = 0; c < columns.Count; c++)
        {
            foreach (var space in columns[c]) At[space] = new Point(x, At[space].Y);
            double right = x + columns[c].Max(s => widths[s]);
            int lane = 0;
            foreach (var (wire, from, to) in Lanes(passes[c]))
            {
                double at = right + Margin + lane++ * Lane;
                if (points[wire].Count == 0) points[wire].Add(new Point(x + widths[tree[wire].From], from));
                points[wire].Add(new Point(at, from));
                points[wire].Add(new Point(at, to));
            }
            Width = right;
            x = right + 2 * Margin + Math.Max(1, lane - 1) * Lane;
        }
        for (int w = 0; w < tree.Count; w++)
        {
            points[w].Add(new Point(At[tree[w].To].X, At[tree[w].To].Y + Entry));
            Wires.Add(new Wire(tree[w], points[w]));
        }

        // Wires may pass above the first or below the last card
        double top = Math.Min(0, Wires.SelectMany(w => w.Points).Select(p => p.Y - 6).DefaultIfEmpty(0).Min());
        double bottom = Math.Max(Height, Wires.SelectMany(w => w.Points).Select(p => p.Y + 6).DefaultIfEmpty(0).Max());
        if (top < 0)
        {
            foreach (var space in At.Keys.ToList()) At[space] = new Point(At[space].X, At[space].Y - top);
            for (int w = 0; w < Wires.Count; w++) Wires[w] = Wires[w] with { Points = Wires[w].Points.Select(p => new Point(p.X, p.Y - top)).ToList() };
        }
        Height = bottom - top;
    }

    private static bool Passes(double y, (int Wire, double In, double Out) p) => y > Math.Min(p.In, p.Out) && y < Math.Max(p.In, p.Out);

    /// <summary>Crossings with the lane of a left of the one of b: b comes in across a's lane and a goes out across b's.</summary>
    private static int Cost((int Wire, double In, double Out) a, (int Wire, double In, double Out) b) => (Passes(b.In, a) ? 1 : 0) + (Passes(a.Out, b) ? 1 : 0);

    /// <summary>The order of the lanes between two columns, from left to right, with the fewest crossings.</summary>
    private static List<(int Wire, double In, double Out)> Lanes(List<(int Wire, double In, double Out)> passes)
    {
        var order = new List<(int Wire, double In, double Out)>();
        void Insert((int Wire, double In, double Out) pass)
        {
            int best = 0, least = int.MaxValue;
            for (int at = 0; at <= order.Count; at++)
            {
                int cost = order.Take(at).Sum(o => Cost(o, pass)) + order.Skip(at).Sum(o => Cost(pass, o));
                if (cost < least) (best, least) = (at, cost);
            }
            order.Insert(best, pass);
        }
        foreach (var pass in passes) Insert(pass);
        for (int round = 0; round < 3; round++)
            foreach (var pass in passes)
            {
                order.Remove(pass);
                Insert(pass);
            }
        return order;
    }

    /// <summary>One column, or as many equal ones as needed to keep the map readable.</summary>
    private static IEnumerable<List<string>> Split(List<string> spaces, Dictionary<string, double> heights)
    {
        if (spaces.Count == 0) yield break;
        double all = spaces.Sum(s => heights[s] + RowGap), limit = all / Math.Ceiling(all / FullColumn), used = 0;
        var column = new List<string>();
        foreach (var space in spaces)
        {
            if (column.Count > 0 && used + heights[space] / 2 > limit)
            {
                yield return column;
                (column, used) = (new(), 0);
            }
            column.Add(space);
            used += heights[space] + RowGap;
        }
        yield return column;
    }
}
