using System.Collections.Concurrent;

namespace AzureSpeechProject.Tests.TestDoubles;

/// <summary>HTTP boundary stub: answers every request with <paramref name="respond"/> and records what was sent.</summary>
internal sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    private readonly ConcurrentQueue<HttpRequestMessage> _requests = new();

    public IReadOnlyCollection<HttpRequestMessage> Requests => [.. _requests];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _requests.Enqueue(request);
        return Task.FromResult(respond(request));
    }
}
