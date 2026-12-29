using System.ComponentModel.DataAnnotations;

namespace StructTrace.Web.Models;

/// <summary>A PDF an administrator uploaded. The file itself is in StudyDocumentFile.</summary>
public class StudyDocument
{
    public int Id { get; set; }

    [Required, MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    /// <summary>An AIVisual or DSAVisual topic title, or a topic the administrator made up.</summary>
    [Required, MaxLength(80)]
    public string Topic { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    [Required, MaxLength(200)]
    public string FileName { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// The bytes of a PDF. Kept in its own table, so listing documents never loads the files.
/// They are in the database because Render deletes uploaded files when the site restarts.
/// </summary>
public class StudyDocumentFile
{
    public int StudyDocumentId { get; set; }
    public StudyDocument Document { get; set; } = null!;

    [Required]
    public byte[] Content { get; set; } = [];
}

/// <summary>The upload and edit form.</summary>
public class DocumentForm
{
    [StringLength(150, ErrorMessage = "Keep the title to {1} characters.")]
    public string? Title { get; set; }

    public string? Topic { get; set; }

    [StringLength(80, ErrorMessage = "Keep the topic to {1} characters.")]
    public string? NewTopic { get; set; }

    [StringLength(500, ErrorMessage = "Keep the description to {1} characters.")]
    public string? Description { get; set; }

    public IFormFile? File { get; set; }
}

public class DocumentFormViewModel
{
    public DocumentForm Form { get; set; } = new();

    /// <summary>The document being edited, or null for a new upload.</summary>
    public StudyDocument? Existing { get; set; }

    /// <summary>Topics that were made up for earlier uploads.</summary>
    public IReadOnlyList<string> OtherTopics { get; set; } = [];

    public long UsedBytes { get; set; }
}

public class DocumentListViewModel
{
    public IReadOnlyList<StudyDocument> Documents { get; set; } = [];
}
