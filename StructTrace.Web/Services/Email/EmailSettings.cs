namespace StructTrace.Web.Services.Email;

/// <summary>
/// The "Email" section of appsettings.json / user secrets / environment variables.
///
/// Brevo (use this on Render: its free plan blocks the SMTP ports):
///   BrevoApiKey = an API key from Brevo,
///   FromAddress = a sender address that is verified in Brevo.
///
/// Gmail over SMTP (works on your own computer; needs 2-Step Verification
/// and an App Password):
///   Host = smtp.gmail.com, Port = 587, EnableSsl = true,
///   UserName = your Gmail address, Password = the 16-letter App Password,
///   FromAddress = the same Gmail address.
///
/// Port 587 (STARTTLS) is required: the .NET SMTP client cannot use port 465.
/// Keep the key and the password out of appsettings.json - store them with:
///   dotnet user-secrets set "Email:BrevoApiKey" "your-api-key"
/// </summary>
public sealed class EmailSettings
{
    /// <summary>When set, emails go through Brevo's web API instead of SMTP.</summary>
    public string BrevoApiKey { get; set; } = "";

    /// <summary>
    /// The most people an administrator can email at once. Brevo's free plan sends
    /// 300 emails a day, so this leaves room for welcome and password-reset emails.
    /// </summary>
    public int MaxBroadcastRecipients { get; set; } = 250;

    public string Host { get; set; } = "";

    public int Port { get; set; } = 587;

    public bool EnableSsl { get; set; } = true;

    public string UserName { get; set; } = "";

    public string Password { get; set; } = "";

    public string FromAddress { get; set; } = "";

    public string FromName { get; set; } = "StructTrace";

    /// <summary>Optional. Where replies go. When empty, they go to the sender address.</summary>
    public string ReplyTo { get; set; } = "";

    public string ReplyAddress =>
        string.IsNullOrWhiteSpace(ReplyTo) ? SenderAddress : ReplyTo;

    /// <summary>
    /// Optional. When set, emails are written to this folder as .eml files
    /// instead of being sent. Handy for testing without a mail account.
    /// </summary>
    public string? PickupDirectory { get; set; }

    public bool UsesBrevo => !string.IsNullOrWhiteSpace(BrevoApiKey);

    /// <summary>True when the SMTP settings are filled in.</summary>
    public bool CanSend =>
        !string.IsNullOrWhiteSpace(Host) &&
        !string.IsNullOrWhiteSpace(UserName) &&
        !string.IsNullOrWhiteSpace(Password);

    public string SenderAddress =>
        string.IsNullOrWhiteSpace(FromAddress) ? UserName : FromAddress;
}
