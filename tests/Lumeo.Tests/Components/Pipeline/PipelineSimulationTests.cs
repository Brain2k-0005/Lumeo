using Xunit;

namespace Lumeo.Tests.Components.PipelineSimulationTests;

/// <summary>The run of a pipeline as plain data: no timers, only elapsed milliseconds.</summary>
public class PipelineSimulationTests
{
    private static PipelineSimulation Sim(int n, (int, int)[] edges, double step = 100, double edge = 50)
        => new(n, edges.Select(e => (e.Item1, e.Item2)).ToList(), Enumerable.Repeat(step, n).ToArray(), edge);

    [Fact]
    public void Start_Runs_Every_Step_Without_An_Input()
    {
        var sim = Sim(3, [(0, 2)]);
        sim.Start();
        Assert.Equal(PipelineSimulation.PipelineNodeState.Running, sim.Nodes[0]);
        Assert.Equal(PipelineSimulation.PipelineNodeState.Running, sim.Nodes[1]);
        Assert.Equal(PipelineSimulation.PipelineNodeState.Waiting, sim.Nodes[2]);
    }

    [Fact]
    public void A_Step_Finishing_Fills_Its_Outgoing_Edges_Then_Starts_The_Next_Step()
    {
        var sim = Sim(2, [(0, 1)]);
        sim.Start();
        var done = sim.Step(100);
        Assert.Equal([0], done);
        Assert.Equal(PipelineSimulation.EdgeState.Filling, sim.Edges[0]);
        Assert.Equal(PipelineSimulation.PipelineNodeState.Waiting, sim.Nodes[1]);
        sim.Step(50);
        Assert.Equal(PipelineSimulation.EdgeState.Full, sim.Edges[0]);
        Assert.Equal(PipelineSimulation.PipelineNodeState.Running, sim.Nodes[1]);
        Assert.Equal([1], sim.Step(100));
        Assert.True(sim.Finished);
    }

    [Fact]
    public void A_Step_With_Several_Inputs_Waits_For_All_Of_Them()
    {
        // 0 (100ms) and 1 (300ms) both feed 2
        var sim = new PipelineSimulation(3, [(0, 2), (1, 2)], [100, 300, 100], 50);
        sim.Start();
        sim.Step(100);
        sim.Step(50);
        Assert.Equal(PipelineSimulation.EdgeState.Full, sim.Edges[0]);
        Assert.Equal(PipelineSimulation.PipelineNodeState.Waiting, sim.Nodes[2]);   // the other input has not arrived
        sim.Step(150);                                                       // step 1 done at 300
        Assert.Equal(PipelineSimulation.PipelineNodeState.Waiting, sim.Nodes[2]);
        sim.Step(50);                                                        // its edge is full at 350
        Assert.Equal(PipelineSimulation.PipelineNodeState.Running, sim.Nodes[2]);
    }

    [Fact]
    public void One_Large_Step_Equals_Many_Small_Ones()
    {
        var edges = new[] { (0, 1), (0, 2), (1, 3), (2, 3) };
        var a = Sim(4, edges);
        var b = Sim(4, edges);
        a.Start();
        b.Start();
        var doneA = a.Step(1000);
        var doneB = new List<int>();
        for (var i = 0; i < 1000; i++) doneB.AddRange(b.Step(1));
        Assert.Equal(doneA, doneB);
        Assert.Equal(a.Nodes, b.Nodes);
        Assert.Equal(a.Edges, b.Edges);
        Assert.True(a.Finished);
        Assert.Equal(3, doneA.IndexOf(3));   // the join finishes last
    }

    [Fact]
    public void NextEventMs_Is_The_Nearest_Finish_Or_Null_When_Idle()
    {
        var sim = new PipelineSimulation(2, [(0, 1)], [100, 100], 50);
        Assert.Null(sim.NextEventMs);
        sim.Start();
        Assert.Equal(100, sim.NextEventMs);
        sim.Step(40);
        Assert.Equal(60, sim.NextEventMs!.Value, 6);
    }

    [Fact]
    public void Reset_Returns_To_Waiting_And_Unstarted()
    {
        var sim = Sim(2, [(0, 1)]);
        sim.Start();
        sim.Step(1000);
        sim.Reset();
        Assert.False(sim.Started);
        Assert.All(sim.Nodes, n => Assert.Equal(PipelineSimulation.PipelineNodeState.Waiting, n));
        Assert.All(sim.Edges, e => Assert.Equal(PipelineSimulation.EdgeState.Idle, e));
        Assert.False(sim.Finished);
    }

    [Fact]
    public void CompleteAll_Shows_The_Finished_Picture()
    {
        var sim = Sim(3, [(0, 1), (1, 2)]);
        sim.CompleteAll();
        Assert.True(sim.Finished);
        Assert.Null(sim.NextEventMs);
    }

    [Fact]
    public void An_Empty_Pipeline_Is_Never_Finished()
    {
        var sim = Sim(0, []);
        sim.Start();
        Assert.False(sim.Finished);
        Assert.Empty(sim.Step(1000));
    }

    [Fact]
    public void Related_Is_Everything_Upstream_And_Downstream_Plus_The_Node_Itself()
    {
        // 0 -> 1 -> 2, 3 -> 2, 4 isolated
        var sim = Sim(5, [(0, 1), (1, 2), (3, 2)]);
        Assert.Equal(new HashSet<int> { 0, 1, 2, 3 }, sim.Related(2));
        Assert.Equal(new HashSet<int> { 0, 1, 2 }, sim.Related(1));
        Assert.Equal(new HashSet<int> { 4 }, sim.Related(4));
    }

    [Fact]
    public void A_Zero_Duration_Step_Still_Takes_A_Millisecond_And_Cannot_Spin_Forever()
    {
        var sim = new PipelineSimulation(2, [(0, 1)], [0, 0], 0);
        sim.Start();
        sim.Step(1000);
        Assert.True(sim.Finished);
    }
}
