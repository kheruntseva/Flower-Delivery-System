using FlowerDelivery.Consensus;
using Xunit;

namespace FlowerDelivery.Tests;

public class ConsensusTests
{
    [Fact]
    public void Nodes_HaveUniqueIds()
    {
        var cluster = new Cluster(5);
        var ids = cluster.Nodes.Select(n => n.Id).ToList();
        Assert.Equal(5, ids.Distinct().Count());
    }

    [Fact]
    public void Nodes_StartAvailableAndFollower()
    {
        var cluster = new Cluster(5);
        foreach (var node in cluster.Nodes)
        {
            Assert.Equal(NodeStatus.Available, node.Status);
            Assert.Equal(NodeRole.Follower, node.Role);
        }
    }

    [Fact]
    public void ElectLeader_PicksHighestAvailableId()
    {
        var cluster = new Cluster(5);
        var leader = cluster.ElectLeader();
        Assert.NotNull(leader);
        Assert.Equal(5, leader.Id);
        Assert.Equal(NodeRole.Leader, leader.Role);
    }

    [Fact]
    public void ElectLeader_ExcludesFailedNode()
    {
        var cluster = new Cluster(5);
        cluster.FailNode(5);
        var leader = cluster.ElectLeader();
        Assert.NotNull(leader);
        Assert.Equal(4, leader.Id);
    }

    [Fact]
    public void FailedNode_CannotBeLeader()
    {
        var cluster = new Cluster(5);
        cluster.FailNode(5);
        cluster.FailNode(4);
        var leader = cluster.ElectLeader();
        Assert.NotNull(leader);
        Assert.Equal(3, leader.Id);
    }

    [Fact]
    public void AllFailed_NoLeader()
    {
        var cluster = new Cluster(5);
        foreach (var node in cluster.Nodes) node.Fail();
        var leader = cluster.ElectLeader();
        Assert.Null(leader);
    }

    [Fact]
    public void LeaderFailure_TriggersReelection()
    {
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        cluster.FailNode(5);
        Assert.Equal(NodeStatus.Failed, cluster.Nodes.First(n => n.Id == 5).Status);
        var newLeader = cluster.ElectLeader();
        Assert.NotNull(newLeader);
        Assert.Equal(4, newLeader.Id);
    }

    [Fact]
    public void Majority_ForFiveNodes_IsThree()
    {
        var cluster = new Cluster(5);
        Assert.Equal(3, cluster.Majority);
    }

    [Fact]
    public void Majority_ForFourNodes_IsThree()
    {
        var cluster = new Cluster(4);
        Assert.Equal(3, cluster.Majority);
    }

    [Fact]
    public void PositiveVote_CountsAsYes()
    {
        var cluster = new Cluster(5);
        foreach (var node in cluster.Nodes)
            node.VotePreference = true;
        cluster.ElectLeader();
        var (yes, _, _) = cluster.ProposeAndVote("Version=10");
        Assert.True(yes >= 3);
    }

    [Fact]
    public void Consensus_AchievedWithMajority()
    {
        var cluster = new Cluster(5);
        foreach (var node in cluster.Nodes.Take(cluster.Majority - 1))
            node.VotePreference = true;
        cluster.ElectLeader();
        var (_, _, consensus) = cluster.ProposeAndVote("Version=10");
        Assert.True(consensus);
    }

    [Fact]
    public void Consensus_NotAchievedWithoutMajority()
    {
        var cluster = new Cluster(5);
        cluster.FailNode(3);
        cluster.FailNode(4);
        cluster.FailNode(5);
        foreach (var node in cluster.Nodes)
            node.VotePreference = true;
        cluster.ElectLeader();
        var (_, _, consensus) = cluster.ProposeAndVote("Version=13");
        Assert.False(consensus);
    }

    [Fact]
    public void NodeFailure_HandledWithoutCrash()
    {
        var cluster = new Cluster(5);
        cluster.FailNode(1);
        cluster.FailNode(2);
        cluster.FailNode(3);
        var leader = cluster.ElectLeader();
        Assert.NotNull(leader);
    }

    [Fact]
    public void LeaderChange_UpdatesRoles()
    {
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        Assert.Equal(NodeRole.Leader, cluster.Nodes.First(n => n.Id == 5).Role);
        cluster.FailNode(5);
        cluster.ElectLeader();
        Assert.Equal(NodeStatus.Failed, cluster.Nodes.First(n => n.Id == 5).Status);
        Assert.Equal(NodeRole.Leader, cluster.Nodes.First(n => n.Id == 4).Role);
    }

    [Fact]
    public void NegativeVote_CountsAsNo()
    {
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        foreach (var node in cluster.Nodes.Where(n => n.Id != 5 && n.IsAvailable()))
            node.VotePreference = false;
        var (yes, no, _) = cluster.ProposeAndVote("Version=10");
        Assert.True(no > 0, "At least one NO vote should be counted.");
    }

    [Fact]
    public void Consensus_NotAchievedWithTooManyNoVotes()
    {
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        foreach (var node in cluster.Nodes.Where(n => n.Id != 5 && n.IsAvailable()))
            node.VotePreference = false;
        var (_, _, consensus) = cluster.ProposeAndVote("Version=10");
        Assert.False(consensus, "Consensus should not be achieved when YES votes are below majority.");
    }
}
