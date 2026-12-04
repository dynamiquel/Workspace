using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Workspace.Core.Backend;
using Workspace.Core.Services;

namespace Workspace.Core.Tests.Services;

public sealed class CodeReviewServiceTests
{
    private static readonly P4Context Context = new("localhost:1666", "bob", "bob-dev", null);

    [Fact]
    public async Task FindReview_UsesV9AndReturnsTheFirstId()
    {
        var handler = new FakeHandler(request =>
            request.RequestUri!.AbsolutePath == "/api/version"
                ? Json("""{"apiVersions":["v10","v9"]}""")
                : Json("""{"reviews":[{"id":42}]}"""));
        var service = CreateService(handler);

        var id = await service.FindReviewAsync(Context, 123, TestContext.Current.CancellationToken);

        Assert.Equal(42, id);
        Assert.Contains(handler.Requests, request => request.Uri.AbsolutePath == "/api/v9/reviews");
        Assert.Contains(handler.Requests, request => request.Authorization == "Basic " + Base64("bob:TICKET"));
    }

    [Fact]
    public async Task FindReview_NoV9_UsesTheHighestVersion()
    {
        var handler = new FakeHandler(request =>
            request.RequestUri!.AbsolutePath == "/api/version"
                ? Json("""{"apiVersions":["v10","v11"]}""")
                : Json("""{"reviews":[]}"""));

        var id = await CreateService(handler).FindReviewAsync(Context, 123, TestContext.Current.CancellationToken);

        Assert.Null(id);
        Assert.Contains(handler.Requests, request => request.Uri.AbsolutePath == "/api/v11/reviews");
    }

    [Fact]
    public async Task FindReview_NumericApiVersions_AreNormalizedAndV9IsPreferred()
    {
        var handler = new FakeHandler(request =>
            request.RequestUri!.AbsolutePath == "/api/version"
                ? Json("""{"apiVersions":[10,9]}""")
                : Json("""{"reviews":[{"id":42}]}"""));

        var id = await CreateService(handler).FindReviewAsync(Context, 123, TestContext.Current.CancellationToken);

        Assert.Equal(42, id);
        Assert.Contains(handler.Requests, request => request.Uri.AbsolutePath == "/api/v9/reviews");
    }

    [Fact]
    public async Task CreateReview_StringId_IsParsed()
    {
        var handler = new FakeHandler(request =>
            request.RequestUri!.AbsolutePath == "/api/version"
                ? Json("""{"apiVersions":["v9"]}""")
                : Json("""{"review":{"id":"77"}}"""));

        var id = await CreateService(handler).CreateReviewAsync(Context, 123, null, TestContext.Current.CancellationToken);

        Assert.Equal(77, id);
    }

    [Fact]
    public async Task CreateReview_PostsFormFieldsAndReturnsTheId()
    {
        string? body = null;
        var handler = new FakeHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/version")
            {
                return Json("""{"apiVersions":["v9"]}""");
            }

            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return Json("""{"review":{"id":77}}""");
        });

        var id = await CreateService(handler).CreateReviewAsync(Context, 123, "A review", TestContext.Current.CancellationToken);

        Assert.Equal(77, id);
        Assert.Equal("change=123&description=A+review", body);
    }

    [Fact]
    public async Task Unauthorized_PromptsOnceAndRetriesWithThePassword()
    {
        var reviews = 0;
        var handler = new FakeHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/version")
            {
                return Json("""{"apiVersions":["v9"]}""");
            }

            reviews++;
            return reviews == 1
                ? new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("no") }
                : Json("""{"reviews":[{"id":5}]}""");
        });
        var prompt = new FakeLoginPrompt("password");
        var service = CreateService(handler, prompt);

        var id = await service.FindReviewAsync(Context, 123, TestContext.Current.CancellationToken);

        Assert.Equal(5, id);
        Assert.Equal(1, prompt.Requests);
        Assert.Equal("Basic " + Base64("bob:password"), handler.Requests[^1].Authorization);
    }

    [Fact]
    public async Task Unauthorized_CancelledPrompt_ThrowsCancelled()
    {
        var handler = new FakeHandler(request =>
            request.RequestUri!.AbsolutePath == "/api/version"
                ? Json("""{"apiVersions":["v9"]}""")
                : new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("no") });
        var service = CreateService(handler, new FakeLoginPrompt(null));

        var error = await Assert.ThrowsAsync<P4Exception>(
            () => service.FindReviewAsync(Context, 123, TestContext.Current.CancellationToken));

        Assert.Equal(P4ErrorKind.Cancelled, error.Kind);
    }

    [Fact]
    public void ReviewUrl_TrimsTheTrailingSlash()
    {
        Assert.Equal("https://codereview.example.com/reviews/7",
                     CreateService(new FakeHandler(_ => Json("{}"))).ReviewUrl("https://codereview.example.com/", 7));
    }

    private static CodeReviewService CreateService(HttpMessageHandler handler, ILoginPrompt? prompt = null) =>
        new(new FakeRunner(), new HttpClient(handler), prompt ?? new FakeLoginPrompt(null));

    private static string Base64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record Request(HttpMethod Method, Uri Uri, string? Authorization);

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Request> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new Request(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString()));
            return Task.FromResult(respond(request));
        }
    }

    private sealed class FakeLoginPrompt(string? password) : ILoginPrompt
    {
        public int Requests { get; private set; }

        public Task<string?> RequestPasswordAsync(P4Context ctx, string? error, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(password);
        }

        public Task<bool> ConfirmTrustAsync(P4Context ctx, string serverMessage, string? fingerprint, CancellationToken ct) =>
            Task.FromResult(false);
    }

    private sealed class FakeRunner : IP4Runner
    {
        public IAsyncEnumerable<P4Output> StreamAsync(P4Context ctx, P4Command cmd, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<P4Result> RunAsync(P4Context ctx, P4Command cmd, CancellationToken ct, bool throwOnError = true)
        {
            if (cmd.Name == "property")
            {
                return Task.FromResult(new P4Result(
                    [new P4Record(new Dictionary<string, string> { ["value"] = "https://codereview.example.com/" })],
                    [], 0, ""));
            }

            if (cmd.Name == "tickets")
            {
                return Task.FromResult(new P4Result([], [], 0, "localhost:1666 (bob) TICKET\n"));
            }

            throw new NotSupportedException(cmd.Name);
        }
    }
}
