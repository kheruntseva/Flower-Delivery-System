namespace FlowerDelivery.Consensus;

public enum NodeStatus { Available, Failed }
public enum NodeRole { Leader, Follower }

public sealed class Node
{
    public int Id { get; }
    public NodeStatus Status { get; set; } = NodeStatus.Available;
    public NodeRole Role { get; set; } = NodeRole.Follower;
    public List<Node> Peers { get; } = new();
    public bool VotePreference { get; set; } = false;
    public int? ConfigurationVersion { get; set; }
    public string? LastDecision { get; set; }
    public bool OrderAccepted { get; set; }

    public Node(int id) => Id = id;

    public bool IsAvailable() => Status == NodeStatus.Available;

    public void Fail() => Status = NodeStatus.Failed;

    public void Recover()
    {
        Status = NodeStatus.Available;
        Role = NodeRole.Follower;
    }
}
