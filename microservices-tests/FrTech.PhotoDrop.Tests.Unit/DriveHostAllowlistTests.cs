using System.Net;
using System.Text;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Storage;
using PhotoDrop.Infrastructure.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>The Bearer token goes only to https hosts under googleusercontent.com, also after a redirect (§ 5 of the plan, B3).</summary>
public class DriveHostAllowlistTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Theory]
    [InlineData("https://lh3.googleusercontent.com/abc=s220", true)]
    [InlineData("https://LH3.GoogleUserContent.com/abc=s220", true)]
    [InlineData("https://drive-thirdparty.googleusercontent.com/x", true)]
    [InlineData("http://lh3.googleusercontent.com/abc", false)]
    [InlineData("https://googleusercontent.com/abc", false)]
    [InlineData("https://evilgoogleusercontent.com/abc", false)]
    [InlineData("https://googleusercontent.com.evil.example/abc", false)]
    [InlineData("https://lh3.googleusercontent.com@evil.example/abc", false)]
    [InlineData("https://user:pass@lh3.googleusercontent.com/abc", false)]
    [InlineData("https://lh3.googleusercontent.com:8443/abc", false)]
    [InlineData("https://evil.example/lh3.googleusercontent.com", false)]
    [InlineData("//lh3.googleusercontent.com/abc", false)]
    [InlineData("not a url", false)]
    public void Only_https_googleusercontent_hosts_are_trusted(string url, bool expected) =>
        Assert.Equal(expected, GoogleDriveProvider.IsContentUrl(url));

    [Theory]
    [InlineData("https://lh3.googleusercontent.com/abc=s220", "https://lh3.googleusercontent.com/abc=s1600")]
    [InlineData("https://lh3.googleusercontent.com/abc=s1", "https://lh3.googleusercontent.com/abc=s1600")]
    [InlineData("https://lh3.googleusercontent.com/abc", "https://lh3.googleusercontent.com/abc")]
    [InlineData("https://lh3.googleusercontent.com/abc=w200-h100", "https://lh3.googleusercontent.com/abc=w200-h100")]
    [InlineData("https://lh3.googleusercontent.com/s220/abc", "https://lh3.googleusercontent.com/s220/abc")]
    public void Preview_size_replaces_only_the_trailing_size_suffix(string link, string expected) =>
        Assert.Equal(expected, GoogleDriveProvider.WithSize(link, 1600));

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(string Url, string? Authorization)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Json(string thumbnailLink) =>
        new(HttpStatusCode.OK) { Content = new StringContent($$"""{"thumbnailLink":"{{thumbnailLink}}"}""", Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Picture() =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("image/png") } } };

    private static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    private static GoogleDriveProvider Provider(Stub stub) =>
        new(new HttpClient(stub), new ProviderConfiguration(), new LimitsConfiguration(), TimeProvider.System);

    [Fact]
    public async Task Thumbnail_link_on_a_foreign_host_never_gets_the_token()
    {
        var stub = new Stub(_ => Json("https://evil.example/abc=s220"));

        var error = await Assert.ThrowsAsync<StorageException>(() => Provider(stub).GetThumbnailAsync("secret-token", "file-1", None));

        Assert.Equal(StorageErrorKind.NotFound, error.Kind);
        var single = Assert.Single(stub.Requests);
        Assert.StartsWith("https://www.googleapis.com/drive/v3/files/file-1", single.Url);
        Assert.DoesNotContain(stub.Requests, r => r.Url.Contains("evil.example", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Thumbnail_link_on_http_is_refused()
    {
        var stub = new Stub(_ => Json("http://lh3.googleusercontent.com/abc=s220"));

        await Assert.ThrowsAsync<StorageException>(() => Provider(stub).GetThumbnailAsync("secret-token", "file-1", None));

        Assert.Single(stub.Requests);
    }

    [Fact]
    public async Task Thumbnail_and_preview_use_the_link_with_their_size_and_the_token()
    {
        var stub = new Stub(request => request.RequestUri!.Host == "www.googleapis.com" ? Json("https://lh3.googleusercontent.com/abc=s220") : Picture());
        var provider = Provider(stub);

        await using var thumbnail = await provider.GetThumbnailAsync("secret-token", "file-1", None);
        await using var preview = await provider.GetPreviewAsync("secret-token", "file-1", None);

        Assert.Equal("image/png", thumbnail!.ContentType);
        Assert.Equal("image/png", preview!.ContentType);
        Assert.Equal("https://lh3.googleusercontent.com/abc=s220", stub.Requests[1].Url);
        Assert.Equal("https://lh3.googleusercontent.com/abc=s1600", stub.Requests[3].Url);
        Assert.Equal("Bearer secret-token", stub.Requests[3].Authorization);
    }

    [Fact]
    public async Task Preview_without_a_size_suffix_falls_back_to_the_thumbnail_link()
    {
        var stub = new Stub(request => request.RequestUri!.Host == "www.googleapis.com" ? Json("https://lh3.googleusercontent.com/abc") : Picture());

        await using var preview = await Provider(stub).GetPreviewAsync("secret-token", "file-1", None);

        Assert.NotNull(preview);
        Assert.Equal("https://lh3.googleusercontent.com/abc", stub.Requests[1].Url);
    }

    [Fact]
    public async Task Redirect_to_a_foreign_host_is_not_followed()
    {
        var stub = new Stub(request => request.RequestUri!.Host switch
        {
            "www.googleapis.com" => Json("https://lh3.googleusercontent.com/abc=s220"),
            _ => Redirect("https://evil.example/steal"),
        });

        await Assert.ThrowsAsync<StorageException>(() => Provider(stub).GetThumbnailAsync("secret-token", "file-1", None));

        Assert.Equal(2, stub.Requests.Count);
        Assert.DoesNotContain(stub.Requests, r => r.Url.Contains("evil.example", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Redirect_inside_googleusercontent_is_followed_with_the_token()
    {
        var stub = new Stub(request => request.RequestUri!.Host switch
        {
            "www.googleapis.com" => Json("https://lh3.googleusercontent.com/abc=s220"),
            "lh3.googleusercontent.com" => Redirect("https://lh4.googleusercontent.com/def"),
            _ => Picture(),
        });

        await using var picture = await Provider(stub).GetThumbnailAsync("secret-token", "file-1", None);

        Assert.NotNull(picture);
        Assert.Equal(3, stub.Requests.Count);
        Assert.Equal(("https://lh4.googleusercontent.com/def", "Bearer secret-token"), stub.Requests[2]);
    }

    [Fact]
    public async Task Endless_redirects_stop()
    {
        var stub = new Stub(request => request.RequestUri!.Host == "www.googleapis.com"
            ? Json("https://lh3.googleusercontent.com/abc=s220")
            : Redirect("https://lh3.googleusercontent.com/again"));

        var error = await Assert.ThrowsAsync<StorageException>(() => Provider(stub).GetThumbnailAsync("secret-token", "file-1", None));

        Assert.Equal(StorageErrorKind.Failed, error.Kind);
        Assert.Equal(5, stub.Requests.Count);
    }
}
