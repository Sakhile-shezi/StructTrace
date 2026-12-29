using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StructTrace.Web.Models;
using StructTrace.Web.Services.Email;

namespace StructTrace.Web.Controllers;

/// <summary>
/// Lets an administrator email every user, or only the students.
/// Locked accounts are left out. Each person gets their own email,
/// so nobody sees anybody else's address.
/// </summary>
[Authorize(Roles = AppRoles.Admin)]
[Route("Admin/Email")]
public class AdminEmailController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly EmailQueue _queue;
    private readonly EmailDelivery _delivery;
    private readonly IOptionsMonitor<EmailSettings> _settings;
    private readonly ILogger<AdminEmailController> _logger;

    public AdminEmailController(
        UserManager<ApplicationUser> userManager,
        EmailQueue queue,
        EmailDelivery delivery,
        IOptionsMonitor<EmailSettings> settings,
        ILogger<AdminEmailController> logger)
    {
        _userManager = userManager;
        _queue = queue;
        _delivery = delivery;
        _settings = settings;
        _logger = logger;
    }

    // GET /Admin/Email
    [HttpGet("")]
    public Task<IActionResult> Index() => FormAsync(new AdminEmailForm());

    // POST /Admin/Email/Test  (sends to the administrator only, and waits for the answer)
    [HttpPost("Test")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Test([Bind(Prefix = "Form")] AdminEmailForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return await FormAsync(form);

        var me = await _userManager.GetUserAsync(User);
        if (string.IsNullOrWhiteSpace(me?.Email)) return Challenge();

        try
        {
            await _delivery.DeliverAsync(Compose(me, form), cancellationToken);
            ViewData["Success"] = $"Test sent to {me.Email}. Check it, then send it to everyone.";
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "The test email to {Recipient} was not sent.", me.Email);
            ViewData["Error"] = $"The test was not sent. {ex.Message}";
        }

        return await FormAsync(form);
    }

    // POST /Admin/Email/Send
    [HttpPost("Send")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send([Bind(Prefix = "Form")] AdminEmailForm form)
    {
        if (!ModelState.IsValid) return await FormAsync(form);

        var recipients = await RecipientsAsync(form.Audience);
        var max = _settings.CurrentValue.MaxBroadcastRecipients;

        if (recipients.Count == 0)
        {
            ViewData["Error"] = "Nobody matches that choice, so nothing was sent.";
            return await FormAsync(form);
        }

        if (recipients.Count > max)
        {
            ViewData["Error"] = $"That is {recipients.Count} people, and the limit is {max} at a time. Nothing was sent.";
            return await FormAsync(form);
        }

        var messages = recipients.Select(user => Compose(user, form)).ToList();

        if (!_queue.TryEnqueueBroadcast(form.Subject.Trim(), messages))
        {
            ViewData["Error"] = "The previous message is still being sent. Wait for it to finish, then try again.";
            return await FormAsync(form);
        }

        _logger.LogInformation("{Admin} queued \"{Subject}\" for {Count} users.",
            User.Identity?.Name, form.Subject, messages.Count);

        // Redirect, so refreshing the page cannot send the message again.
        TempData["AdminMessage"] = $"Sending to {messages.Count} {(messages.Count == 1 ? "person" : "people")}. Progress is shown below.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- helpers ----------

    private async Task<IActionResult> FormAsync(AdminEmailForm form) =>
        View("Index", new AdminEmailViewModel
        {
            Form = form,
            EveryoneCount = (await RecipientsAsync(EmailAudience.Everyone)).Count,
            StudentCount = (await RecipientsAsync(EmailAudience.Students)).Count,
            MaxRecipients = _settings.CurrentValue.MaxBroadcastRecipients,
            MyEmail = (await _userManager.GetUserAsync(User))?.Email ?? "",
            Latest = _queue.LatestBroadcast
        });

    private async Task<List<ApplicationUser>> RecipientsAsync(EmailAudience audience)
    {
        var users = audience == EmailAudience.Students
            ? await _userManager.GetUsersInRoleAsync(AppRoles.Student)
            : await _userManager.Users.ToListAsync();

        var now = DateTimeOffset.UtcNow;

        return users
            .Where(u => !string.IsNullOrWhiteSpace(u.Email) && !(u.LockoutEnd > now))
            .DistinctBy(u => u.Email, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private EmailMessage Compose(ApplicationUser user, AdminEmailForm form) =>
        EmailTemplates.Announcement(user.Email!, user.DisplayName, form.Subject.Trim(), form.Message,
            $"{Request.Scheme}://{Request.Host}{Request.PathBase}");
}
