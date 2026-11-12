using System.Net;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>
/// An in-process stand-in for the Stripe API: it records each request and answers with the next queued reply,
/// so a test needs no network, no web server and no host fixture. Like a real handler it reports on each answer the
/// request it answers, which the plugin checks to make sure the answer came from the host it called.
/// </summary>
public sealed class StubStripeHandler : HttpMessageHandler
{
    /// <summary>The replies still to be sent, oldest first.</summary>
    private readonly Queue<Reply> _replies = new();

    /// <summary>The requests received so far, in order.</summary>
    private readonly List<RecordedRequest> _requests = [];

    /// <summary>Gets the requests received so far, in order.</summary>
    public IReadOnlyList<RecordedRequest> Requests => _requests;

    /// <summary>Queues a successful JSON reply.</summary>
    /// <param name="json">The response body.</param>
    public void Enqueue(string json)
    {
        _replies.Enqueue(new Reply(HttpStatusCode.OK, json, null, null, null, false));
    }

    /// <summary>Queues a reply with a given status.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="body">The response body.</param>
    public void Enqueue(HttpStatusCode status, string body)
    {
        _replies.Enqueue(new Reply(status, body, null, null, null, false));
    }

    /// <summary>Queues a failure raised instead of a reply, as a transport error or a client timeout would be.</summary>
    /// <param name="failure">The exception the send raises.</param>
    public void EnqueueFailure(Exception failure)
    {
        _replies.Enqueue(new Reply(HttpStatusCode.OK, string.Empty, failure, null, null, false));
    }

    /// <summary>
    /// Queues a reply with the given content, for a body of unknown or misstated length or one that breaks.
    /// </summary>
    /// <param name="content">The content to answer; it can be read once.</param>
    public void EnqueueContent(HttpContent content)
    {
        _replies.Enqueue(new Reply(HttpStatusCode.OK, string.Empty, null, content, null, false));
    }

    /// <summary>Queues a reply that says it came from another address, as after a redirect.</summary>
    /// <param name="json">The response body.</param>
    /// <param name="finalUri">The address the answer says it came from.</param>
    public void EnqueueFrom(string json, Uri finalUri)
    {
        _replies.Enqueue(new Reply(HttpStatusCode.OK, json, null, null, finalUri, false));
    }

    /// <summary>Queues a reply that is never sent: the request waits until it is cancelled.</summary>
    public void EnqueueHang()
    {
        _replies.Enqueue(new Reply(HttpStatusCode.OK, string.Empty, null, null, null, true));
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

        var reply = _replies.Dequeue();
        if (reply.Failure is not null)
        {
            throw reply.Failure;
        }

        if (reply.Hangs)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        return new HttpResponseMessage(reply.Status)
        {
            Content = reply.Content ?? new StringContent(reply.Body, Encoding.UTF8, "application/json"),
            RequestMessage = new HttpRequestMessage(request.Method, reply.FinalUri ?? request.RequestUri),
        };
    }

    /// <summary>One queued reply.</summary>
    /// <param name="Status">The HTTP status.</param>
    /// <param name="Body">The body text, used when <paramref name="Content"/> is null.</param>
    /// <param name="Failure">The exception to raise instead of answering, or null.</param>
    /// <param name="Content">The content to answer, or null to answer <paramref name="Body"/>.</param>
    /// <param name="FinalUri">
    /// The address the answer says it came from, or null for the address that was called.
    /// </param>
    /// <param name="Hangs">Whether the request waits until it is cancelled instead of being answered.</param>
    private sealed record Reply(
        HttpStatusCode Status,
        string Body,
        Exception? Failure,
        HttpContent? Content,
        Uri? FinalUri,
        bool Hangs);
}
