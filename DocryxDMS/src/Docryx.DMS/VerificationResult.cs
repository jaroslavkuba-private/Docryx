namespace Docryx.DMS;

/// <summary>Outcome of <see cref="DocumentService.VerifyAsync"/>.</summary>
/// <param name="DocumentId">The verified document.</param>
/// <param name="Problems">Human readable findings; empty when everything matches.</param>
public sealed record VerificationResult(string DocumentId, IReadOnlyList<string> Problems)
{
    /// <summary>True when no problem was found.</summary>
    public bool IsValid => Problems.Count == 0;
}
