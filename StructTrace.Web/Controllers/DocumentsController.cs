using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using StructTrace.Web.Models;
using StructTrace.Web.Services.Documents;

namespace StructTrace.Web.Controllers;

/// <summary>
/// PDF documents, grouped by topic. Anyone who is signed in can view and download them.
/// Only administrators can upload, edit and delete them.
/// </summary>
[Authorize]
[Route("Documents")]
public class DocumentsController : Controller
{
    private readonly IDocumentStore _store;
    private readonly ILogger<DocumentsController> _logger;

    public DocumentsController(IDocumentStore store, ILogger<DocumentsController> logger)
    {
        _store = store;
        _logger = logger;
    }

    // GET /Documents
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        try
        {
            return View(new DocumentListViewModel { Documents = await _store.ListAsync(ct: ct) });
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Could not list the documents. Has the AddDocuments migration been applied?");
            ViewData["Error"] = "The documents can't be loaded right now. Try again in a minute.";
            return View(new DocumentListViewModel());
        }
    }

    // GET /Documents/Open/5  (shows the PDF in the browser)
    [HttpGet("Open/{id:int}")]
    public Task<IActionResult> Open(int id, CancellationToken ct) => SendAsync(id, "inline", ct);

    // GET /Documents/Download/5
    [HttpGet("Download/{id:int}")]
    public Task<IActionResult> Download(int id, CancellationToken ct) => SendAsync(id, "attachment", ct);

    // GET /api/documents?page=/dsa-visualizer/topic-05-bst/index.html
    // Used by visualizer-guard.js to list a topic's documents on its own page.
    [HttpGet("/api/documents")]
    public async Task<IActionResult> ForPage(string? page, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";

        var topic = DocumentRules.TopicOfPage(page);
        if (topic == null) return Json(Array.Empty<object>());

        try
        {
            var documents = await _store.ListAsync(topic, ct);
            return Json(documents.Select(d => new
            {
                title = d.Title,
                description = d.Description,
                size = DocumentRules.Size(d.SizeBytes),
                open = $"/Documents/Open/{d.Id}",
                download = $"/Documents/Download/{d.Id}"
            }));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Could not list the documents. Has the AddDocuments migration been applied?");
            return Json(Array.Empty<object>());
        }
    }

    // ---------- administrators ----------

    [HttpGet("Upload")]
    [Authorize(Roles = AppRoles.Admin)]
    public Task<IActionResult> Upload(string? topic, CancellationToken ct) =>
        FormAsync(new DocumentForm { Topic = topic }, null, ct);

    [HttpPost("Upload")]
    [Authorize(Roles = AppRoles.Admin)]
    [RequestSizeLimit(DocumentRules.MaxFileBytes + 5 * 1024 * 1024)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Upload([Bind(Prefix = "Form")] DocumentForm form, CancellationToken ct)
    {
        byte[] content = [];

        if (form.File is not { Length: > 0 })
        {
            ModelState.AddModelError("Form.File", "Choose a PDF.");
        }
        else if (form.File.Length > DocumentRules.MaxFileBytes)
        {
            ModelState.AddModelError("Form.File",
                $"That file is {DocumentRules.Size(form.File.Length)}. The limit is {DocumentRules.Size(DocumentRules.MaxFileBytes)}.");
        }
        else
        {
            using var memory = new MemoryStream((int)form.File.Length);
            await form.File.CopyToAsync(memory, ct);
            content = memory.ToArray();

            if (!DocumentRules.IsPdf(content))
            {
                ModelState.AddModelError("Form.File", "That file isn't a PDF.");
            }
            else if (await _store.UsedBytesAsync(ct) + content.Length > DocumentRules.MaxTotalBytes)
            {
                ModelState.AddModelError("Form.File", "There isn't enough space left. Delete some documents first.");
            }
        }

        var topic = await ReadTopicAsync(form, ct);
        if (!ModelState.IsValid) return await FormAsync(form, null, ct);

        var fileName = DocumentRules.TidyFileName(form.File!.FileName);
        var document = new StudyDocument
        {
            Title = string.IsNullOrWhiteSpace(form.Title) ? DocumentRules.TitleFromFileName(fileName) : form.Title.Trim(),
            Topic = topic!,
            Description = string.IsNullOrWhiteSpace(form.Description) ? null : form.Description.Trim(),
            FileName = fileName,
            SizeBytes = content.Length
        };

        try
        {
            await _store.AddAsync(document, content, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Could not save {FileName} ({Size}).", fileName, DocumentRules.Size(content.Length));
            ModelState.AddModelError("Form.File",
                "The PDF couldn't be saved because the connection to the database failed. Choose the file and try again.");
            return await FormAsync(form, null, ct);
        }

        TempData["AdminMessage"] = $"“{document.Title}” was added to {document.Topic}. You can add another one.";
        return RedirectToAction(nameof(Upload), new { topic = document.Topic });
    }

    [HttpGet("Edit/{id:int}")]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var document = await _store.FindAsync(id, ct);
        if (document == null) return NotFound();

        return await FormAsync(
            new DocumentForm { Title = document.Title, Topic = document.Topic, Description = document.Description },
            document, ct);
    }

    [HttpPost("Edit/{id:int}")]
    [Authorize(Roles = AppRoles.Admin)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, [Bind(Prefix = "Form")] DocumentForm form, CancellationToken ct)
    {
        var document = await _store.FindAsync(id, ct);
        if (document == null) return NotFound();

        if (string.IsNullOrWhiteSpace(form.Title)) ModelState.AddModelError("Form.Title", "Enter a title.");
        var topic = await ReadTopicAsync(form, ct);
        if (!ModelState.IsValid) return await FormAsync(form, document, ct);

        document.Title = form.Title!.Trim();
        document.Topic = topic!;
        document.Description = string.IsNullOrWhiteSpace(form.Description) ? null : form.Description.Trim();
        await _store.UpdateAsync(document, ct);

        TempData["AdminMessage"] = $"“{document.Title}” was saved.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Delete/{id:int}")]
    [Authorize(Roles = AppRoles.Admin)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var document = await _store.FindAsync(id, ct);
        if (document != null)
        {
            await _store.DeleteAsync(id, ct);
            TempData["AdminMessage"] = $"“{document.Title}” was deleted.";
        }

        return RedirectToAction(nameof(Index));
    }

    // ---------- helpers ----------

    private async Task<IActionResult> SendAsync(int id, string disposition, CancellationToken ct)
    {
        var document = await _store.FindAsync(id, ct);
        if (document == null) return NotFound();

        // The browser may keep a copy but must ask each time, so signing out still protects it.
        // When its copy is current, the file isn't read from Neon again.
        var tag = new EntityTagHeaderValue($"\"doc-{document.Id}-{document.SizeBytes}\"");
        Response.Headers.CacheControl = "private, no-cache";
        Response.Headers.ETag = tag.ToString();
        Response.Headers.XContentTypeOptions = "nosniff";

        if (Request.GetTypedHeaders().IfNoneMatch.Any(t => t.Compare(tag, useStrongComparison: false)))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        var content = await _store.ReadAsync(id, ct);
        if (content == null) return NotFound();

        var header = new ContentDispositionHeaderValue(disposition);
        header.SetHttpFileName(document.FileName);
        Response.Headers.ContentDisposition = header.ToString();
        return File(content, "application/pdf");
    }

    /// <summary>The chosen or newly typed topic. Adds an error and returns null when there is none.</summary>
    private async Task<string?> ReadTopicAsync(DocumentForm form, CancellationToken ct)
    {
        var others = await OtherTopicsAsync(ct);

        if (form.Topic == DocumentRules.NewTopic)
        {
            if (!string.IsNullOrWhiteSpace(form.NewTopic)) return DocumentRules.TidyTopic(form.NewTopic, others);
            ModelState.AddModelError("Form.NewTopic", "Enter a name for the new topic.");
            return null;
        }

        if (form.Topic != null && (DocumentRules.IsBuiltIn(form.Topic) || others.Contains(form.Topic))) return form.Topic;

        ModelState.AddModelError("Form.Topic", "Choose a topic.");
        return null;
    }

    private async Task<List<string>> OtherTopicsAsync(CancellationToken ct) =>
        (await _store.ListAsync(ct: ct))
            .Select(d => d.Topic)
            .Distinct()
            .Where(t => !DocumentRules.IsBuiltIn(t))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private async Task<IActionResult> FormAsync(DocumentForm form, StudyDocument? existing, CancellationToken ct) =>
        View("Form", new DocumentFormViewModel
        {
            Form = form,
            Existing = existing,
            OtherTopics = await OtherTopicsAsync(ct),
            UsedBytes = await _store.UsedBytesAsync(ct)
        });
}
