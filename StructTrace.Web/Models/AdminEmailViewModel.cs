using System.ComponentModel.DataAnnotations;
using StructTrace.Web.Services.Email;

namespace StructTrace.Web.Models;

/// <summary>Who an administrator's message goes to.</summary>
public enum EmailAudience
{
    Everyone,
    Students,
    Selected
}

/// <summary>The form on /Admin/Email.</summary>
public class AdminEmailForm
{
    public EmailAudience Audience { get; set; } = EmailAudience.Everyone;

    /// <summary>The user ids that were ticked. Used only when Audience is Selected.</summary>
    public List<string> SelectedIds { get; set; } = [];

    [Required(ErrorMessage = "Enter a subject.")]
    [StringLength(120, ErrorMessage = "Keep the subject to {1} characters.")]
    [RegularExpression(@"[^\r\n]*", ErrorMessage = "Keep the subject on one line.")]
    public string Subject { get; set; } = "";

    [Required(ErrorMessage = "Write a message.")]
    [StringLength(5000, ErrorMessage = "Keep the message to {1} characters.")]
    public string Message { get; set; } = "";
}

public class AdminEmailViewModel
{
    public AdminEmailForm Form { get; set; } = new();
    public IReadOnlyList<ApplicationUser> People { get; set; } = [];
    public int EveryoneCount { get; set; }
    public int StudentCount { get; set; }
    public int MaxRecipients { get; set; }
    public string MyEmail { get; set; } = "";
    public EmailBroadcast? Latest { get; set; }
}
