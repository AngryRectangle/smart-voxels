namespace SmartVoxels.Policies;

/// <summary>Decides each entity independently with a delegate; handy for tests and quick experiments.</summary>
public sealed class DelegatePolicy(Func<PolicyBatch, int, ActionRequest> decide) : IPolicy
{
    public void Decide(PolicyBatch batch)
    {
        var actions = batch.Actions;
        for (int row = 0; row < batch.Count; row++)
        {
            actions[row] = decide(batch, row);
        }
    }
}
