using Xunit;

namespace Lumeo.Tests.Components.GraphGeometryTests;

/// <summary>The shared pure geometry of CenterFlow, NetworkGraph and Pipeline.</summary>
public class GraphGeometryTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(8, 1)]
    [InlineData(9, 2)]
    [InlineData(24, 2)]
    [InlineData(25, 3)]
    [InlineData(200, 7)]
    public void RingCountFor_Is_The_Smallest_Count_That_Fits(int n, int rings)
        => Assert.Equal(n == 0 ? 1 : rings, GraphGeometry.RingCountFor(n));

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(24)]
    [InlineData(40)]
    [InlineData(200)]
    public void RingCounts_Add_Up_And_Never_Leave_A_Ring_Empty(int n)
    {
        var counts = GraphGeometry.RingCounts(n);
        Assert.Equal(n, counts.Sum());
        Assert.All(counts, c => Assert.True(c >= 1));
    }

    [Fact]
    public void RingCounts_Give_Outer_Rings_More_Nodes()
    {
        var counts = GraphGeometry.RingCounts(30);
        for (var i = 1; i < counts.Length; i++) Assert.True(counts[i] >= counts[i - 1]);
    }

    [Fact]
    public void PlaceRings_Is_Deterministic_And_Starts_At_Twelve_OClock()
    {
        var a = GraphGeometry.PlaceRings(12, 50, 50, 40);
        var b = GraphGeometry.PlaceRings(12, 50, 50, 40);
        Assert.Equal(a, b);
        Assert.Equal(12, a.Count);
        Assert.Equal(50, a[0].X, 6);
        Assert.True(a[0].Y < 50);
    }

    [Fact]
    public void PlaceRings_Goes_Clockwise_And_Stays_Inside_The_Outer_Radius()
    {
        var p = GraphGeometry.PlaceRings(4, 0, 0, 10);
        Assert.True(p[1].X > 0);   // clockwise from the top is towards the right
        Assert.All(p, q => Assert.True(Math.Sqrt(q.X * q.X + q.Y * q.Y) <= 10.0001));
    }

    [Fact]
    public void PlaceRings_Of_Nothing_Is_Empty()
        => Assert.Empty(GraphGeometry.PlaceRings(0, 50, 50, 40));

    [Fact]
    public void CurvePath_Reversed_Is_The_Same_Curve_Drawn_Backwards()
    {
        var fwd = GraphGeometry.CurvePath(0, 0, 100, 0, 1);
        var rev = GraphGeometry.CurvePath(0, 0, 100, 0, 1, reverse: true);
        Assert.StartsWith("M 0 0 Q ", fwd);
        Assert.StartsWith("M 100 0 Q ", rev);
        Assert.EndsWith("100 0", fwd);
        Assert.EndsWith("0 0", rev);
        // same control point
        Assert.Equal(fwd.Split('Q')[1].Trim().Split(' ')[..2], rev.Split('Q')[1].Trim().Split(' ')[..2]);
    }

    [Fact]
    public void CurvePath_With_Zero_Curvature_Is_Straight()
        => Assert.Equal("M 0 0 Q 50 0 100 0", GraphGeometry.CurvePath(0, 0, 100, 0, 0));

    // ---- DAG -------------------------------------------------------------------

    [Fact]
    public void Layer_Uses_The_Longest_Path_And_Keeps_Input_Order_Inside_A_Layer()
    {
        // 0 -> 1 -> 3, 0 -> 2 -> 3, 0 -> 3
        var dag = GraphGeometry.Layer(4, [(0, 1), (0, 2), (1, 3), (2, 3), (0, 3)]);
        Assert.Equal([0, 1, 1, 2], dag.Layer);
        Assert.Equal(3, dag.LayerCount);
        Assert.Equal([1, 2, 1], dag.RowsPerLayer);
        Assert.NotEqual(dag.Row[1], dag.Row[2]);
        Assert.Empty(dag.Ignored);
    }

    [Fact]
    public void Layer_Ignores_The_Edge_That_Closes_A_Cycle_And_Still_Lays_Out_Everything()
    {
        var dag = GraphGeometry.Layer(3, [(0, 1), (1, 2), (2, 0)]);
        Assert.Equal([0, 1, 2], dag.Layer);
        Assert.Single(dag.Ignored);
        Assert.Equal((2, 0), dag.Ignored[0]);
        Assert.Equal(2, dag.Forward.Count);
    }

    [Fact]
    public void Layer_Ignores_Self_Loops_Duplicates_And_Out_Of_Range_Edges()
    {
        var dag = GraphGeometry.Layer(2, [(0, 0), (0, 1), (0, 1), (5, 1), (-1, 0)]);
        Assert.Equal([0, 1], dag.Layer);
        Assert.Single(dag.Forward);
        Assert.Single(dag.Ignored);
    }

    [Fact]
    public void Layer_Of_Isolated_Nodes_Puts_Them_All_In_The_First_Layer()
    {
        var dag = GraphGeometry.Layer(3, []);
        Assert.Equal([0, 0, 0], dag.Layer);
        Assert.Equal([3], dag.RowsPerLayer);
        Assert.Equal([0, 1, 2], dag.Row);
    }

    [Fact]
    public void Layer_Of_Nothing_Is_Empty()
    {
        var dag = GraphGeometry.Layer(0, []);
        Assert.Equal(0, dag.LayerCount);
        Assert.Empty(dag.Layer);
    }

    [Fact]
    public void Layer_Reorders_Rows_To_Untangle_Crossing_Edges()
    {
        // layer 0: a(0) b(1); layer 1: c(2) d(3) with a->d and b->c. Sorting by neighbours puts d above c.
        var dag = GraphGeometry.Layer(4, [(0, 3), (1, 2)]);
        Assert.True(dag.Row[3] < dag.Row[2]);
    }

    [Fact]
    public void Layer_Is_Deterministic()
    {
        var edges = new List<(int, int)> { (0, 2), (1, 2), (2, 3), (2, 4), (3, 5), (4, 5), (1, 4) };
        var a = GraphGeometry.Layer(6, edges);
        var b = GraphGeometry.Layer(6, edges);
        Assert.Equal(a.Layer, b.Layer);
        Assert.Equal(a.Row, b.Row);
    }

    [Fact]
    public void Layer_Handles_A_Long_Chain_Without_Recursion_Trouble()
    {
        var edges = Enumerable.Range(0, 99).Select(i => (i, i + 1)).ToList();
        var dag = GraphGeometry.Layer(100, edges);
        Assert.Equal(100, dag.LayerCount);
    }
}
