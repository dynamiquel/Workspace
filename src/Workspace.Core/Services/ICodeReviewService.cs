using Workspace.Core.Backend;

namespace Workspace.Core.Services;

public interface ICodeReviewService
{
    Task<string?> GetCodeReviewUrlAsync(P4Context ctx, CancellationToken ct);
    Task<int?> FindReviewAsync(P4Context ctx, int change, CancellationToken ct);
    Task<int> CreateReviewAsync(P4Context ctx, int change, string? description, CancellationToken ct);
    string ReviewUrl(string codeReviewUrl, int reviewId);
}
