namespace FlowerDelivery.Consensus;

public sealed class Cluster
{
    public List<Node> Nodes { get; }
    public int Majority => Nodes.Count / 2 + 1;

    public Cluster(int count = 5)
    {
        Nodes = Enumerable.Range(1, count).Select(i => new Node(i)).ToList();
        foreach (var node in Nodes)
            foreach (var peer in Nodes.Where(n => n.Id != node.Id))
                node.Peers.Add(peer);
    }

    public Node? ElectLeader()
    {
        Journal.Add("Election started");
        foreach (var node in Nodes)
            Journal.Add($"Node {node.Id} {(node.IsAvailable() ? "AVAILABLE" : "FAILED")}");

        var leader = Nodes.Where(n => n.IsAvailable()).OrderByDescending(n => n.Id).FirstOrDefault();
        foreach (var node in Nodes) node.Role = NodeRole.Follower;
        if (leader != null) leader.Role = NodeRole.Leader;
        if (leader != null)
            Journal.Add($"Node {leader.Id} elected as LEADER");
        else
            Journal.Add("No leader elected");
        return leader;
    }

    public void HeartbeatCheck(int fromId, int toId)
    {
        var target = Nodes.FirstOrDefault(n => n.Id == toId);
        if (target == null)
        {
            Journal.Add($"Node {fromId} → Node {toId}: NO RESPONSE");
            return;
        }
        if (!target.IsAvailable())
        {
            Journal.Add($"Node {fromId} → Node {toId}: NO RESPONSE");
            target.Fail();
            Journal.Add($"Node {target.Id} → FAILED");
        }
        else
        {
            Journal.Add($"Node {fromId} → Node {toId}: ALIVE");
        }
    }

    public void FailNode(int id)
    {
        var node = Nodes.FirstOrDefault(n => n.Id == id);
        if (node == null) return;
        node.Fail();
        Journal.Add($"Node {id} → FAILED");
        if (node.Role == NodeRole.Leader)
        {
            Journal.Add("Leader failed, starting new election");
            ElectLeader();
        }
    }

    public void RecoverNode(int id)
    {
        var node = Nodes.FirstOrDefault(n => n.Id == id);
        if (node == null) return;
        node.Recover();
        node.Role = NodeRole.Follower;
        Journal.Add($"Node {id} → AVAILABLE");
    }

    public (int Yes, int No, bool Consensus) ProposeAndVote(string value)
    {
        var leader = Nodes.FirstOrDefault(n => n.Role == NodeRole.Leader && n.IsAvailable());
        if (leader == null)
        {
            Journal.Add("No available leader");
            return (0, 0, false);
        }

        Journal.Add($"Leader Node {leader.Id} → PROPOSE {value}");
        var yes = 0;
        var no = 0;

        foreach (var node in Nodes.Where(n => n.Id != leader.Id && n.IsAvailable()))
        {
            var vote = node.VotePreference ? "YES" : "NO";
            Journal.Add($"Node {node.Id} → {vote}");
            if (vote == "YES") yes++; else no++;
        }
        yes++;
        Journal.Add($"Node {leader.Id} → YES");

        Journal.Add($"YES = {yes}");
        Journal.Add($"Majority = {Majority}");
        var consensus = yes >= Majority;
        Journal.Add(consensus ? "CONSENSUS ACHIEVED" : "CONSENSUS NOT ACHIEVED");
        return (yes, no, consensus);
    }

    public void SimulateLeaderFailAndRecover()
    {
        var leader = Nodes.FirstOrDefault(n => n.Role == NodeRole.Leader);
        if (leader == null) { Journal.Add("No leader to fail"); return; }

        Journal.Add($"=== SIMULATE: Leader Node {leader.Id} is current leader ===");
        Journal.Add($"Before failure:");
        ShowStatus();

        FailNode(leader.Id);
        Journal.Add($"After failure of Node {leader.Id}:");

        ShowStatus();

        RecoverNode(leader.Id);
        Journal.Add($"After recovery of Node {leader.Id}:");
        ShowStatus();

        Journal.Add("New voting round:");
        var (yes, no, consensus) = ProposeAndVote("Version=11");
        Journal.Add($"YES = {yes}, NO = {no}, Majority = {Majority}");
        Journal.Add(consensus ? "CONSENSUS ACHIEVED" : "CONSENSUS NOT ACHIEVED");
    }

    public bool ProposeOrder(int orderId, string customerName)
    {
        var leader = Nodes.FirstOrDefault(n => n.Role == NodeRole.Leader && n.IsAvailable());
        if (leader == null)
        {
            Journal.Add("No available leader found, starting new election");
            ElectLeader();
            leader = Nodes.FirstOrDefault(n => n.Role == NodeRole.Leader && n.IsAvailable());
            if (leader == null)
            {
                Journal.Add("Still no available leader after election");
                return false;
            }
        }

        var proposal = $"AcceptOrder OrderId={orderId} Customer={customerName}";
        Journal.Add($"Leader Node {leader.Id} → PROPOSE {proposal}");
        var yes = 0;
        var no = 0;

        foreach (var node in Nodes.Where(n => n.Id != leader.Id && n.IsAvailable()))
        {
            var vote = node.VotePreference ? "YES" : "NO";
            Journal.Add($"Node {node.Id} → {vote}");
            if (vote == "YES") yes++; else no++;
        }
        yes++;
        Journal.Add($"Node {leader.Id} → YES");

        Journal.Add($"YES = {yes}");
        Journal.Add($"Majority = {Majority}");
        var consensus = yes >= Majority;

        if (consensus)
        {
            Journal.Add("CONSENSUS ACHIEVED");
            foreach (var node in Nodes.Where(n => n.IsAvailable()))
            {
                node.ConfigurationVersion = orderId;
                node.LastDecision = $"Order #{orderId} for {customerName} ACCEPTED";
                node.OrderAccepted = true;
            }
            Journal.Add($"Order #{orderId} for {customerName} ACCEPTED by consensus.");
        }
        else
        {
            Journal.Add("CONSENSUS NOT ACHIEVED");
            Journal.Add($"Order #{orderId} for {customerName} REJECTED: no consensus.");
        }

        return consensus;
    }

    public void ShowStatus()
    {
        foreach (var node in Nodes.OrderBy(n => n.Id))
            Journal.Add($"Node {node.Id} → {node.Status}, Role: {node.Role}");
    }
}