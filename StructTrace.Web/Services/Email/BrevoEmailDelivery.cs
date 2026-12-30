using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace StructTrace.Web.Services.Email;

/// <summary>
/// The email was refused for a reason that trying again will not fix,
/// such as a wrong API key or a sender address that is not verified.
/// </summary>
public sealed class EmailRejectedException(string message) : Exception(message);


/// <summary>
/// Sends one email through Brevo's web API. It uses ordinary HTTPS, so it also
/// works on Render's free plan, which blocks the ports that SMTP needs.
/// </summary>
public sealed class BrevoEmailDelivery
{
    public const string HttpClientName = "brevo";

    // Brevo refuses longer names, and a StructTrace name can have 80 characters.
    private const int MaxNameLength = 70;

    private readonly IHttpClientFactory _clients;
    private readonly IOptionsMonitor<EmailSettings> _settings;

    public BrevoEmailDelivery(IHttpClientFactory clients, IOptionsMonitor<EmailSettings> settings)
    {
        _clients = clients;
        _settings = settings;
    }

    public async Task DeliverAsync(EmailMessage email, CancellationToken cancellationToken)
    {
        var settings = _settings.CurrentValue;

        if (string.IsNullOrWhiteSpace(settings.SenderAddress))
        {
            throw new EmailRejectedException("Set Email:FromAddress to the sender address you verified in Brevo.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "v3/smtp/email")
        {
            Content = JsonContent.Create(Payload(email, settings))
        };
        request.Headers.Add("api-key", settings.BrevoApiKey.Trim());

        using var response = await _clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode) return;

        var problem = $"Brevo answered {(int)response.StatusCode}: " +
                      ErrorMessage(await response.Content.ReadAsStringAsync(cancellationToken));

        // Too many requests, or a problem on Brevo's side: worth trying again.
        if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
        {
            throw new HttpRequestException(problem, null, response.StatusCode);
        }

        throw new EmailRejectedException(problem);
    }

    public static Dictionary<string, object> Payload(EmailMessage email, EmailSettings settings) => new()
    {
        ["sender"] = Person(settings.SenderAddress, settings.FromName),
        // Brevo replaces a Gmail sender with its own address, so say where replies must go.
        ["replyTo"] = Person(settings.ReplyAddress, settings.FromName),
        ["to"] = new[] { Person(email.ToAddress, email.ToName) },
        ["subject"] = email.Subject,
        ["htmlContent"] = email.HtmlBody,
        ["textContent"] = email.TextBody
    };

    private static Dictionary<string, string> Person(string address, string? name)
    {
        var person = new Dictionary<string, string> { ["email"] = address.Trim() };

        name = name?.Trim() ?? "";
        if (name.Length > MaxNameLength) name = name[..MaxNameLength].TrimEnd();
        if (name.Length > 0) person["name"] = name;

        return person;
    }

    /// <summary>Brevo explains errors as {"code": "...", "message": "..."}.</summary>
    public static string ErrorMessage(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind == JsonValueKind.Object &&
                json.RootElement.TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.String)
            {
                return message.GetString()!;
            }
        }
        catch (JsonException)
        {
            // Not JSON: fall through.
        }

        return "no explanation given.";
    }
}


/// <summary>Picks how an email is delivered: Brevo when it has a key, otherwise SMTP or a file.</summary>
public sealed class EmailDelivery
{
    private readonly BrevoEmailDelivery _brevo;
    private readonly SmtpEmailDelivery _smtp;
    private readonly IOptionsMonitor<EmailSettings> _settings;
    private readonly ILogger<EmailDelivery> _logger;

    public EmailDelivery(
        BrevoEmailDelivery brevo,
        SmtpEmailDelivery smtp,
        IOptionsMonitor<EmailSettings> settings,
        ILogger<EmailDelivery> logger)
    {
        _brevo = brevo;
        _smtp = smtp;
        _settings = settings;
        _logger = logger;
    }

    public async Task DeliverAsync(EmailMessage email, CancellationToken cancellationToken)
    {
        var settings = _settings.CurrentValue;

        if (settings.UsesBrevo && string.IsNullOrWhiteSpace(settings.PickupDirectory))
        {
            await _brevo.DeliverAsync(email, cancellationToken);
            _logger.LogInformation("Email \"{Subject}\" sent to {Recipient} through Brevo.", email.Subject, email.ToAddress);
            return;
        }

        await _smtp.DeliverAsync(email, cancellationToken);
    }
}
