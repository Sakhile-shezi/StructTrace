using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using StructTrace.Web.Services.Email;

namespace StructTrace.Tests;

/// <summary>Sending through Brevo's web API. Nothing here uses the internet.</summary>
public class BrevoEmailDeliveryTests
{
    private static readonly EmailMessage Mail = new("thandi@example.com", "Thandi", "Hello", "<p>Hi</p>", "Hi");

    private static EmailSettings Settings() =>
        new() { BrevoApiKey = "test-key", FromAddress = "sender@example.com", FromName = "StructTrace" };

    [Fact]
    public async Task Sends_the_email_with_the_key_in_a_header()
    {
        var brevo = new FakeBrevo(HttpStatusCode.Created, "{}");
        await brevo.Delivery(Settings()).DeliverAsync(Mail, default);

        Assert.Equal("https://api.brevo.com/v3/smtp/email", brevo.Url);
        Assert.Equal("test-key", brevo.Key);

        var body = JsonDocument.Parse(brevo.Body!).RootElement;
        Assert.Equal("sender@example.com", body.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("thandi@example.com", body.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Equal("Hello", body.GetProperty("subject").GetString());
        Assert.Equal("<p>Hi</p>", body.GetProperty("htmlContent").GetString());
        Assert.Equal("Hi", body.GetProperty("textContent").GetString());
    }

    [Fact]
    public async Task A_refused_email_says_why_and_is_not_retried()
    {
        var brevo = new FakeBrevo(HttpStatusCode.Unauthorized, """{"code":"unauthorized","message":"Key not found"}""");
        var error = await Assert.ThrowsAsync<EmailRejectedException>(
            () => brevo.Delivery(Settings()).DeliverAsync(Mail, default));

        Assert.Contains("401", error.Message);
        Assert.Contains("Key not found", error.Message);
    }

    [Fact]
    public async Task A_problem_at_Brevo_can_be_retried()
    {
        var brevo = new FakeBrevo(HttpStatusCode.ServiceUnavailable, "down");
        await Assert.ThrowsAsync<HttpRequestException>(
            () => brevo.Delivery(Settings()).DeliverAsync(Mail, default));
    }

    [Fact]
    public void Names_are_cut_to_the_length_Brevo_allows()
    {
        var payload = JsonSerializer.Serialize(
            BrevoEmailDelivery.Payload(Mail with { ToName = new string('a', 80) }, Settings()));

        Assert.Contains(new string('a', 70), payload);
        Assert.DoesNotContain(new string('a', 71), payload);
    }

    [Fact]
    public void Replies_go_to_the_sender_unless_another_address_is_set()
    {
        var settings = Settings();
        string ReplyTo() => JsonDocument.Parse(JsonSerializer.Serialize(BrevoEmailDelivery.Payload(Mail, settings)))
            .RootElement.GetProperty("replyTo").GetProperty("email").GetString()!;

        Assert.Equal("sender@example.com", ReplyTo());
        settings.ReplyTo = "help@example.com";
        Assert.Equal("help@example.com", ReplyTo());
    }

    private sealed class FakeBrevo(HttpStatusCode status, string answer) : HttpMessageHandler, IHttpClientFactory
    {
        public string? Url, Key, Body;

        public BrevoEmailDelivery Delivery(EmailSettings settings) => new(this, new FixedOptions(settings));

        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new Uri("https://api.brevo.com/") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Url = request.RequestUri!.ToString();
            Key = request.Headers.GetValues("api-key").Single();
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(answer) };
        }
    }

    private sealed class FixedOptions(EmailSettings value) : IOptionsMonitor<EmailSettings>
    {
        public EmailSettings CurrentValue => value;
        public EmailSettings Get(string? name) => value;
        public IDisposable? OnChange(Action<EmailSettings, string?> listener) => null;
    }
}

/// <summary>Messages an administrator sends to many users.</summary>
public class BroadcastTests
{
    private static EmailMessage Mail(string to) => new(to, null, "News", "<p>x</p>", "x");

    [Fact]
    public async Task Account_emails_go_before_a_message_to_everyone()
    {
        var queue = new EmailQueue();
        Assert.True(queue.TryEnqueueBroadcast("News", new[] { Mail("a@example.com"), Mail("b@example.com") }));
        await queue.EnqueueAsync(Mail("reset@example.com"));

        var order = new List<string>();
        await foreach (var mail in queue.ReadAllAsync(default))
        {
            order.Add(mail.ToAddress);
            if (order.Count == 3) break;
        }

        Assert.Equal(new[] { "reset@example.com", "a@example.com", "b@example.com" }, order);
    }

    [Fact]
    public void A_second_message_waits_until_the_first_is_finished()
    {
        var queue = new EmailQueue();
        Assert.True(queue.TryEnqueueBroadcast("One", new[] { Mail("a@example.com") }));
        Assert.False(queue.TryEnqueueBroadcast("One", new[] { Mail("a@example.com") }));

        queue.LatestBroadcast!.RecordSent();
        Assert.True(queue.TryEnqueueBroadcast("Two", new[] { Mail("a@example.com") }));
    }

    [Fact]
    public void The_message_is_plain_text_with_paragraphs()
    {
        var mail = EmailTemplates.Announcement("x@example.com", "Thandi", "Exam <tips>",
            "First line\r\nSecond line\r\n\r\n<b>New</b> paragraph", "https://example.com/");

        Assert.Equal("Exam <tips>", mail.Subject);
        Assert.Contains("Hi Thandi,", mail.HtmlBody);
        Assert.Contains("First line<br>Second line</p>", mail.HtmlBody);
        Assert.Contains("&lt;b&gt;New&lt;/b&gt; paragraph", mail.HtmlBody);
        Assert.Contains("<b>New</b> paragraph", mail.TextBody);
        Assert.DoesNotContain(".com//", mail.HtmlBody);
    }
}
