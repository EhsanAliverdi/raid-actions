namespace RaidActions.Autoplay;

/// <summary>Inbox token refills that wait at the cap (bot round 22, <see cref="RefillGate"/>).</summary>
public interface IRefillGame
{
    /// <summary>The token resources whose last-day inbox entry the last inbox visit found at the cap (read once, then empty).</summary>
    IReadOnlyCollection<string> TakeCappedRefills() => [];

    /// <summary>
    /// Opens the inbox and takes the entries of this token (a refill or plain tokens) that are in their last day; the tokens must be below the cap
    /// (the game refuses at the cap). How many entries were taken; a dry run presses nothing.
    /// </summary>
    Task<int> CollectRefillAsync(string resource, bool dryRun, CancellationToken ct) => Task.FromResult(0);
}
