using Workspace.Core.Backend;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeCodeReviewService : ICodeReviewService
{
    public string? Url { get; set; }

    public int? Review { get; set; }

    public int CreatedReview { get; set; } = 77;

    public List<int> Found { get; } = [];

    public List<(int Change, string? Description)> Created { get; } = [];

    public Task<string?> GetCodeReviewUrlAsync(P4Context ctx, CancellationToken ct) => Task.FromResult(Url);

    public Task<int?> FindReviewAsync(P4Context ctx, int change, CancellationToken ct)
    {
        Found.Add(change);
        return Task.FromResult(Review);
    }

    public Task<int> CreateReviewAsync(P4Context ctx, int change, string? description, CancellationToken ct)
    {
        Created.Add((change, description));
        return Task.FromResult(CreatedReview);
    }

    public string ReviewUrl(string codeReviewUrl, int reviewId) => $"{codeReviewUrl.TrimEnd('/')}/reviews/{reviewId}";
}
