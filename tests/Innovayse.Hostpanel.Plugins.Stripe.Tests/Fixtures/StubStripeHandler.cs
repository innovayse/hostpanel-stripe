using System.Net;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>
/// An in-process stand-in for the Stripe API: it records each request and answers with the next queued reply,
/// so a test needs no network, no web server and no host fixture.
/// </summary>
public sealed class StubStripeHandler : HttpMessageHandler
{
    /// <summary>The replies still to be sent, oldest first.</summary>
    private readonly Queue<(HttpStatusCode Status, string Body, Exception? Failure)> _replies = new();

    /// <summary>The requests received so far, in order.</summary>
    private readonly List<RecordedRequest> _requests = [];

    /// <summary>Gets the requests received so far, in order.</summary>
    public IReadOnlyList<RecordedRequest> Requests => _requests;

    /// <summary>Queues a successful JSON reply.</summary>
    /// <param name="json">The response body.</param>
    public void Enqueue(string json)
    {
        _replies.Enqueue((HttpStatusCode.OK, json, null));
    }

    /// <summary>Queues a reply with a given status.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="body">The response body.</param>
    public void Enqueue(HttpStatusCode status, string body)
    {
        _replies.Enqueue((status, body, null));
    }

    /// <summary>Queues a failure raised instead of a reply, as a transport error or a client timeout would be.</summary>
    /// <param name="failure">The exception the send raises.</param>
    public void EnqueueFailure(Exception failure)
    {
        _replies.Enqueue((HttpStatusCode.OK, string.Empty, failure));
    }

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        request.Headers.TryGetValues("Idempotency-Key", out var keys);
        request.Headers.TryGetValues("Stripe-Version", out var versions);
        _requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!.PathAndQuery,
            request.RequestUri.Host,
            body,
            request.Headers.Authorization?.ToString(),
            keys?.SingleOrDefault(),
            versions?.SingleOrDefault()));

        if (_replies.Count == 0)
        {
            throw new InvalidOperationException("The stub Stripe API has no reply queued for " + request.RequestUri);
        }

        var (status, reply, failure) = _replies.Dequeue();
        if (failure is not null)
        {
            throw failure;
        }

        return new HttpResponseMessage(status)
        {
            Content = new StringContent(reply, Encoding.UTF8, "application/json"),
        };
    }
}
