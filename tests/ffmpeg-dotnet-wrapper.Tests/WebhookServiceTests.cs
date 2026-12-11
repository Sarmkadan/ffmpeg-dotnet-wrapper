using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using FFmpegDotnetWrapper.Events;
using FFmpegDotnetWrapper.Integration;
using FFmpegDotnetWrapper.Policies;

using FluentAssertions;

using Microsoft.Extensions.Logging;

using Moq;

using Xunit;

namespace FFmpegDotnetWrapper.Tests;

public class WebhookServiceTests
{
    private const string KnownSecret = "test-signing-secret";
    private const string KnownTimestamp = "1700000000";
    private const string KnownBody = "{\"id\":\"evt-1\",\"n\":1}";
    private const string KnownSignature = "sha256=9bd1aafa3f07a2d7db91f7de7b8309366ee42eccb2eab5c34f6781f877b46147";

    private readonly Mock<ILogger<WebhookService>> _loggerMock = new();
    private readonly Mock<IHttpClientFactory> _httpClientFactoryMock = new();

    private sealed record CapturedRequest(IReadOnlyDictionary<string, string> Headers, string Body);

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<int, HttpResponseMessage> _respond;

        public StubHttpMessageHandler(Func<int, HttpResponseMessage> respond)
        {
            _respond = respond;
        }

        public List<CapturedRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var header in request.Headers.Concat(request.Content!.Headers))
            {
                headers[header.Key] = string.Join(",", header.Value);
            }

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Add(new CapturedRequest(headers, body));
            return _respond(Requests.Count);
        }
    }

    private WebhookService CreateService(HttpMessageHandler handler, IRetryPolicy? retryPolicy = null)
    {
        _httpClientFactoryMock.Setup(x => x.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(handler));
        return new WebhookService(_loggerMock.Object, _httpClientFactoryMock.Object, retryPolicy);
    }

    private static IRetryPolicy RetryOnHttpFailures(int maxAttempts, int initialDelayMilliseconds = 1) =>
        new FFmpegDotnetWrapper.Integration.ExponentialBackoffRetryPolicy(
            maxAttempts: maxAttempts,
            initialDelayMilliseconds: initialDelayMilliseconds,
            jitterFactor: 0.0);

    private static WebhookEndpoint CreateEndpoint(string? signingSecret = null) => new()
    {
        Url = "https://example.com/webhook",
        SigningSecret = signingSecret
    };

    [Fact]
    public void ComputeSignature_WithKnownVector_ShouldMatchExpectedHmac()
    {
        // Act
        var signature = WebhookService.ComputeSignature(KnownSecret, KnownTimestamp, KnownBody);

        // Assert
        signature.Should().Be(KnownSignature);
    }

    [Fact]
    public void WebhookEndpoint_ToString_ShouldNotContainSigningSecret()
    {
        // Arrange
        var endpoint = CreateEndpoint("super-secret-value-123");

        // Act
        var text = endpoint.ToString();

        // Assert
        text.Should().NotContain("super-secret-value-123");
    }

    [Fact]
    public async Task DeliverEvent_WithSigningSecret_ShouldSendTimestampAndSignatureHeaders()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var service = CreateService(handler);
        var endpoint = CreateEndpoint(KnownSecret);
        await service.RegisterWebhookAsync(endpoint);
        var @event = new OperationCompletedEvent { OperationType = "transcode" };

        // Act
        await service.DeliverEventToWebhooksAsync(@event, nameof(OperationCompletedEvent));

        // Assert
        handler.Requests.Should().HaveCount(1);
        var request = handler.Requests[0];
        var timestamp = request.Headers["X-Webhook-Timestamp"];
        long.TryParse(timestamp, out var unixSeconds).Should().BeTrue();
        unixSeconds.Should().BeCloseTo(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 60);
        request.Headers["X-Webhook-Signature"].Should().Be(WebhookService.ComputeSignature(KnownSecret, timestamp, request.Body));
    }

    [Fact]
    public async Task DeliverEvent_WithoutSigningSecret_ShouldNotSendSignatureHeaders()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var service = CreateService(handler);
        await service.RegisterWebhookAsync(CreateEndpoint());

        // Act
        await service.DeliverEventToWebhooksAsync(new OperationCompletedEvent(), nameof(OperationCompletedEvent));

        // Assert
        var headers = handler.Requests.Single().Headers;
        headers.Should().NotContainKey("X-Webhook-Signature");
        headers.Should().NotContainKey("X-Webhook-Timestamp");
    }

    [Fact]
    public async Task DeliverEvent_WithRetries_ShouldSendSameEventIdOnEveryAttempt()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var service = CreateService(handler, RetryOnHttpFailures(maxAttempts: 3));
        await service.RegisterWebhookAsync(CreateEndpoint(KnownSecret));
        var @event = new OperationCompletedEvent();

        // Act
        await service.DeliverEventToWebhooksAsync(@event, nameof(OperationCompletedEvent));

        // Assert
        handler.Requests.Should().HaveCount(3);
        handler.Requests.Select(r => r.Headers["X-Event-Id"]).Should().OnlyContain(id => id == @event.EventId);
    }

    [Fact]
    public async Task DeliverEvent_WhenCanceledDuringRetry_ShouldStopRetrying()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler(attempt =>
        {
            cts.Cancel();
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        var service = CreateService(handler, RetryOnHttpFailures(maxAttempts: 3, initialDelayMilliseconds: 10_000));
        await service.RegisterWebhookAsync(CreateEndpoint());

        // Act
        Func<Task> act = () => service.DeliverEventToWebhooksAsync(new OperationCompletedEvent(), nameof(OperationCompletedEvent), cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        handler.Requests.Should().HaveCount(1);
    }
}
