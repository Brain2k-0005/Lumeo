namespace Lumeo;

/// <summary>
/// The run of a <see cref="Pipeline"/> as plain data: which step is waiting, running or done, and which edge is
/// still empty, filling or full. It has no timers; the component feeds it elapsed milliseconds, so a run is
/// deterministic and the number of renders is the number of events, never the number of frames.
/// A step starts when every edge into it is full; an edge starts filling when its source step is done.
/// </summary>
internal sealed class PipelineSimulation
{
    internal enum PipelineNodeState { Waiting, Running, Done }
    internal enum EdgeState { Idle, Filling, Full }

    private readonly int _count;
    private readonly (int From, int To)[] _edges;
    private readonly double[] _stepMs;
    private readonly double _edgeMs;
    private readonly int[][] _incoming;
    private readonly int[][] _outgoing;
    private readonly double[] _nodeLeft;
    private readonly double[] _edgeLeft;

    internal PipelineNodeState[] Nodes { get; }
    internal EdgeState[] Edges { get; }

    /// <summary>True from <see cref="Start"/> until <see cref="Reset"/>.</summary>
    internal bool Started { get; private set; }

    internal PipelineSimulation(int count, IReadOnlyList<(int From, int To)> edges, double[] stepMs, double edgeMs)
    {
        _count = count;
        _edges = edges.ToArray();
        _stepMs = stepMs;
        _edgeMs = Math.Max(edgeMs, 1);
        Nodes = new PipelineNodeState[count];
        Edges = new EdgeState[_edges.Length];
        _nodeLeft = new double[count];
        _edgeLeft = new double[_edges.Length];
        _incoming = new int[count][];
        _outgoing = new int[count][];
        for (var i = 0; i < count; i++)
        {
            _incoming[i] = Enumerable.Range(0, _edges.Length).Where(e => _edges[e].To == i).ToArray();
            _outgoing[i] = Enumerable.Range(0, _edges.Length).Where(e => _edges[e].From == i).ToArray();
        }
    }

    /// <summary>Every step waiting, every edge empty.</summary>
    internal void Reset()
    {
        Started = false;
        Array.Fill(Nodes, PipelineNodeState.Waiting);
        Array.Fill(Edges, EdgeState.Idle);
        Array.Clear(_nodeLeft);
        Array.Clear(_edgeLeft);
    }

    /// <summary>Begins a run: every step without an input starts.</summary>
    internal void Start()
    {
        Reset();
        Started = true;
        for (var i = 0; i < _count; i++)
            if (_incoming[i].Length == 0) BeginNode(i);
    }

    /// <summary>The finished picture: every step done, every edge full.</summary>
    internal void CompleteAll()
    {
        Started = true;
        Array.Fill(Nodes, PipelineNodeState.Done);
        Array.Fill(Edges, EdgeState.Full);
        Array.Clear(_nodeLeft);
        Array.Clear(_edgeLeft);
    }

    internal bool Finished => Started && _count > 0 && Nodes.All(n => n == PipelineNodeState.Done) && Edges.All(e => e == EdgeState.Full);

    /// <summary>Milliseconds until the next step or edge completes, or null when nothing is moving.</summary>
    internal double? NextEventMs
    {
        get
        {
            double? best = null;
            for (var i = 0; i < _count; i++)
                if (Nodes[i] == PipelineNodeState.Running) best = Math.Min(best ?? double.MaxValue, _nodeLeft[i]);
            for (var e = 0; e < _edges.Length; e++)
                if (Edges[e] == EdgeState.Filling) best = Math.Min(best ?? double.MaxValue, _edgeLeft[e]);
            return best;
        }
    }

    /// <summary>
    /// Advances the run by <paramref name="ms"/> and returns the indices of the steps that finished, in order.
    /// Events that fall inside the interval are processed at their exact time, so a large step gives the same result as many small ones.
    /// </summary>
    internal List<int> Step(double ms)
    {
        var completed = new List<int>();
        var guard = 0;
        while (ms > 0 && guard++ < 10_000)
        {
            var next = NextEventMs;
            if (next is null) break;
            var dt = Math.Min(ms, next.Value);
            ms -= dt;
            for (var i = 0; i < _count; i++)
                if (Nodes[i] == PipelineNodeState.Running) _nodeLeft[i] -= dt;
            for (var e = 0; e < _edges.Length; e++)
                if (Edges[e] == EdgeState.Filling) _edgeLeft[e] -= dt;

            for (var i = 0; i < _count; i++)
            {
                if (Nodes[i] != PipelineNodeState.Running || _nodeLeft[i] > 1e-6) continue;
                Nodes[i] = PipelineNodeState.Done;
                completed.Add(i);
                foreach (var e in _outgoing[i])
                {
                    Edges[e] = EdgeState.Filling;
                    _edgeLeft[e] = _edgeMs;
                }
            }
            for (var e = 0; e < _edges.Length; e++)
            {
                if (Edges[e] != EdgeState.Filling || _edgeLeft[e] > 1e-6) continue;
                Edges[e] = EdgeState.Full;
                var to = _edges[e].To;
                if (Nodes[to] == PipelineNodeState.Waiting && _incoming[to].All(x => Edges[x] == EdgeState.Full)) BeginNode(to);
            }
        }
        return completed;
    }

    private void BeginNode(int i)
    {
        Nodes[i] = PipelineNodeState.Running;
        _nodeLeft[i] = Math.Max(_stepMs[i], 1);
    }

    /// <summary>Indices of the steps upstream of <paramref name="node"/>, downstream of it, and the node itself.</summary>
    internal HashSet<int> Related(int node)
    {
        var set = new HashSet<int> { node };
        void Walk(int from, bool up)
        {
            var stack = new Stack<int>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                var u = stack.Pop();
                foreach (var e in up ? _incoming[u] : _outgoing[u])
                {
                    var v = up ? _edges[e].From : _edges[e].To;
                    if (set.Add(v)) stack.Push(v);
                }
            }
        }
        Walk(node, true);
        Walk(node, false);
        return set;
    }
}
