using Mining.Core.Career;

namespace Mining.Core.Tests;

public class CareerCountsTests
{
    [Fact]
    public void Max_clusters_in_a_day_is_the_best_UTC_day()
    {
        var c = new CareerCounts();
        c.ClustersByDay["2026-12-09"] = 10;
        c.ClustersByDay["2026-12-10"] = 3;
        Assert.Equal(10, c.MaxClustersInADay());
        Assert.Equal(0, new CareerCounts().MaxClustersInADay());
    }

    [Fact]
    public void Value_maps_each_count_metric()
    {
        var c = new CareerCounts
        {
            DistinctClusters = 41,
            LegendaryClusters = 2,
            BiggestCluster = 6,
            Rocks = 26,
            RocksWith4Ores = 1,
            RocksOver100t = 3,
            RocksOver80Inert = 4,
        };
        c.OreKinds.UnionWith(["Gold", "Iron"]);
        c.Systems.UnionWith(["Stanton"]);
        c.ClustersByDay["2026-12-09"] = 7;

        Assert.Equal(41, c.Value(Metric.DistinctClusters));
        Assert.Equal(2, c.Value(Metric.OreKinds));
        Assert.Equal(2, c.Value(Metric.LegendaryClusters));
        Assert.Equal(6, c.Value(Metric.BiggestCluster));
        Assert.Equal(1, c.Value(Metric.Systems));
        Assert.Equal(7, c.Value(Metric.MaxClustersInADay));
        Assert.Equal(26, c.Value(Metric.Rocks));
        Assert.Equal(1, c.Value(Metric.RocksWith4Ores));
        Assert.Equal(3, c.Value(Metric.RocksOver100t));
        Assert.Equal(4, c.Value(Metric.RocksOver80Inert));
    }

    [Fact]
    public void Refinery_metrics_are_not_counts()
    {
        Assert.Null(new CareerCounts().Value(Metric.RefineryOrders));
        Assert.Null(new CareerCounts().Value(Metric.PatientOrders));
    }
}
